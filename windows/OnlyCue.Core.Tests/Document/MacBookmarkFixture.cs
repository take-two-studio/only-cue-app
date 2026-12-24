using System.Buffers.Binary;
using System.Text;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Synthesises macOS <c>book</c>-format bookmark blobs: the 0x30-byte header,
/// a data area whose first word is the TOC offset, UTF-8 string items, the
/// path-component array (key 0x1004) and a TOC — the layout Foundation writes
/// and <c>MacBookmarkReader</c> parses. Offsets are relative to the header end.
/// </summary>
internal static class MacBookmarkFixture
{
    public const int HeaderSize = 0x30;
    public const uint PathComponentsKey = 0x1004;
    public const uint StringType = 0x0101;
    public const uint ArrayType = 0x0601;

    /// <summary>Byte offsets (from the blob start) of the interesting parts, so
    /// tests can corrupt exactly one thing.</summary>
    public sealed record Layout(byte[] Blob, int ArrayItemOffset, int FirstStringOffset, int TocOffset);

    public static byte[] Build(params string[] components) => BuildWithLayout(components).Blob;

    public static Layout BuildWithLayout(IReadOnlyList<string> components, bool splitTocChain = false)
    {
        var data = new List<byte>();
        Word(data, 0);  // TOC offset, patched below

        var stringOffsets = new List<int>();
        foreach (var component in components)
        {
            stringOffsets.Add(data.Count);
            Item(data, StringType, Encoding.UTF8.GetBytes(component));
        }

        // An unrelated item first, so the reader has to use the TOC rather than
        // assume the array is the first thing after the strings.
        var decoyOffset = data.Count;
        Item(data, StringType, "decoy"u8.ToArray());

        var arrayOffset = data.Count;
        var arrayPayload = new List<byte>();
        foreach (var offset in stringOffsets)
        {
            Word(arrayPayload, (uint)offset);
        }

        Item(data, ArrayType, [.. arrayPayload]);

        int tocOffset;
        if (splitTocChain)
        {
            // First TOC holds only the decoy and chains to a second TOC with the path.
            tocOffset = data.Count;
            var secondTocAt = tocOffset + 20 + 12;
            Toc(data, nextToc: (uint)secondTocAt, (0x1005, decoyOffset));
            Toc(data, nextToc: 0, (PathComponentsKey, arrayOffset));
        }
        else
        {
            tocOffset = data.Count;
            Toc(data, nextToc: 0, (0x1005, decoyOffset), (PathComponentsKey, arrayOffset));
        }

        var dataBytes = data.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(dataBytes, (uint)tocOffset);

        var blob = new byte[HeaderSize + dataBytes.Length];
        "book"u8.CopyTo(blob);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4), (uint)blob.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), 0x10040000);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12), HeaderSize);
        dataBytes.CopyTo(blob, HeaderSize);

        return new Layout(
            blob,
            HeaderSize + arrayOffset,
            stringOffsets.Count > 0 ? HeaderSize + stringOffsets[0] : -1,
            HeaderSize + tocOffset);
    }

    private static void Toc(List<byte> data, uint nextToc, params (uint Key, int Offset)[] entries)
    {
        Word(data, (uint)(12 + (entries.Length * 12)));  // size
        Word(data, 0xFFFFFFFE);                          // magic
        Word(data, 1);                                   // id
        Word(data, nextToc);
        Word(data, (uint)entries.Length);
        foreach (var (key, offset) in entries)
        {
            Word(data, key);
            Word(data, (uint)offset);
            Word(data, 0);
        }
    }

    private static void Item(List<byte> data, uint type, byte[] payload)
    {
        Word(data, (uint)payload.Length);
        Word(data, type);
        data.AddRange(payload);
        while (data.Count % 4 != 0)
        {
            data.Add(0);
        }
    }

    private static void Word(List<byte> data, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        data.AddRange(bytes.ToArray());
    }
}
