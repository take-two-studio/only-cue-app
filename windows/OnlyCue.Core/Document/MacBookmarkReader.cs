using System.Buffers.Binary;
using System.Text;

namespace OnlyCue.Core.Document;

/// <summary>
/// Reads the cached POSIX path out of a macOS bookmark blob (the <c>book</c>
/// format) without resolving it — the value Swift's
/// <c>MediaRelocator.cachedPath(fromBookmark:)</c> gets from
/// <c>URL.resourceValues(forKeys: [.pathKey], fromBookmarkData:)</c>. On
/// Windows only its file name is used (spec W3); the bytes are never rewritten.
/// </summary>
/// <remarks>
/// <para>Layout (all integers little-endian):</para>
/// <list type="bullet">
/// <item>Header: magic <c>book</c>, uint32 total size, uint32 version, uint32
/// header size (0x30).</item>
/// <item>At the header size: uint32 offset of the first TOC. Every offset in the
/// data area is relative to the header end.</item>
/// <item>TOC: uint32 size, uint32 magic 0xFFFFFFFE, uint32 id, uint32 next-TOC
/// offset (0 = none), uint32 count, then count × (uint32 key, uint32 offset,
/// uint32 reserved).</item>
/// <item>Item: uint32 payload length, uint32 type, payload. Type 0x0101 is a
/// UTF-8 string; 0x0601 an array of uint32 offsets to other items.</item>
/// <item>Key 0x1004 is the path-component array.</item>
/// </list>
/// <para>Input is untrusted (a document from anywhere): every read is
/// bounds-checked, the TOC chain is cycle-guarded, and anything malformed
/// yields <c>null</c> — this never throws.</para>
/// </remarks>
public static class MacBookmarkReader
{
    private const uint TocMagic = 0xFFFFFFFE;
    private const uint PathComponentsKey = 0x1004;
    private const uint StringType = 0x0101;
    private const uint ArrayType = 0x0601;
    private const int MinimumHeaderSize = 16;
    private const int MaxTocs = 64;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The bookmark's cached absolute POSIX path, or <c>null</c> when
    /// the blob is not a readable <c>book</c> bookmark.</summary>
    public static string? CachedPath(byte[] bookmark)
    {
        try
        {
            return Parse(bookmark);
        }
        catch (Exception exception) when (exception is ArgumentException or DecoderFallbackException or OverflowException)
        {
            return null;
        }
    }

    private static string? Parse(byte[] blob)
    {
        if (blob.Length < MinimumHeaderSize || !blob.AsSpan(0, 4).SequenceEqual("book"u8))
        {
            return null;
        }

        if (ReadUInt32(blob, 12) is not { } headerSizeValue || headerSizeValue < MinimumHeaderSize || headerSizeValue > blob.Length)
        {
            return null;
        }

        var dataStart = (int)headerSizeValue;
        if (ReadUInt32(blob, dataStart) is not { } firstToc)
        {
            return null;
        }

        if (FindItemOffset(blob, dataStart, firstToc, PathComponentsKey) is not { } arrayOffset)
        {
            return null;
        }

        if (ReadItem(blob, dataStart, arrayOffset) is not ({ } type, { } payloadStart, { } length)
            || type != ArrayType
            || length % 4 != 0
            || length == 0)
        {
            return null;
        }

        var components = new List<string>();
        for (var index = 0; index < length / 4; index++)
        {
            if (ReadUInt32(blob, payloadStart + (index * 4)) is not { } componentOffset
                || ReadItem(blob, dataStart, componentOffset) is not ({ } componentType, { } start, { } componentLength)
                || componentType != StringType)
            {
                return null;
            }

            components.Add(StrictUtf8.GetString(blob, start, componentLength));
        }

        return "/" + string.Join('/', components);
    }

    /// <summary>Walks the TOC chain from <paramref name="tocOffset"/> for
    /// <paramref name="key"/>; <c>null</c> when absent or the chain is malformed.</summary>
    private static uint? FindItemOffset(byte[] blob, int dataStart, uint tocOffset, uint key)
    {
        var visited = new HashSet<uint>();
        var current = tocOffset;
        while (visited.Count < MaxTocs && visited.Add(current))
        {
            var toc = Absolute(dataStart, current);
            if (toc is not { } at
                || ReadUInt32(blob, at + 4) != TocMagic
                || ReadUInt32(blob, at + 12) is not { } next
                || ReadUInt32(blob, at + 16) is not { } count
                || count > (uint)Math.Max(0, (blob.Length - at - 20) / 12))
            {
                return null;
            }

            for (var entry = 0; entry < (int)count; entry++)
            {
                var entryAt = at + 20 + (entry * 12);
                if (ReadUInt32(blob, entryAt) == key)
                {
                    return ReadUInt32(blob, entryAt + 4);
                }
            }

            if (next == 0)
            {
                return null;
            }

            current = next;
        }

        return null;
    }

    /// <summary>An item's type, payload start (absolute) and payload length,
    /// or <c>null</c> when any part of it lies outside the blob.</summary>
    private static (uint? Type, int? PayloadStart, int? Length) ReadItem(byte[] blob, int dataStart, uint offset)
    {
        if (Absolute(dataStart, offset) is not { } at
            || ReadUInt32(blob, at) is not { } length
            || ReadUInt32(blob, at + 4) is not { } type)
        {
            return (null, null, null);
        }

        var payloadStart = (long)at + 8;
        if (payloadStart + length > blob.Length)
        {
            return (null, null, null);
        }

        return (type, (int)payloadStart, (int)length);
    }

    private static int? Absolute(int dataStart, uint offset)
    {
        var absolute = dataStart + (long)offset;
        return absolute is >= 0 and <= int.MaxValue ? (int)absolute : null;
    }

    private static uint? ReadUInt32(byte[] blob, int offset) =>
        offset >= 0 && offset <= blob.Length - 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(offset, 4))
            : null;
}
