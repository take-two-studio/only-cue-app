using System.Text;

namespace OnlyCue.Core.Document;

/// <summary>
/// The Windows media reference stored in <see cref="MediaReference.BookmarkData"/>
/// (spec W3): <c>OCWP</c> ‖ <c>0x01</c> ‖ the UTF-8 absolute path.
/// </summary>
/// <remarks>
/// Windows has no security-scoped bookmarks, and the schema has no path field,
/// so the opaque bookmark slot carries a platform blob — which is what it
/// already is. macOS fails to resolve this blob as a bookmark and falls back to
/// its relink flow, its existing cross-machine path.
/// </remarks>
public static class WindowsMediaPath
{
    public const byte Version = 0x01;

    private const int HeaderLength = 5;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The four magic bytes, <c>OCWP</c>.</summary>
    public static ReadOnlySpan<byte> Magic => "OCWP"u8;

    public static byte[] Encode(string absolutePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(absolutePath);
        var path = Encoding.UTF8.GetBytes(absolutePath);
        var blob = new byte[HeaderLength + path.Length];
        Magic.CopyTo(blob);
        blob[4] = Version;
        path.CopyTo(blob, HeaderLength);
        return blob;
    }

    /// <summary>The path in a Windows blob, or <c>null</c> for anything else —
    /// a Mac bookmark, a future version, an empty or non-UTF-8 path.</summary>
    public static string? Decode(byte[] blob)
    {
        if (!IsWindowsPath(blob))
        {
            return null;
        }

        try
        {
            return StrictUtf8.GetString(blob, HeaderLength, blob.Length - HeaderLength);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="blob"/> has this format's header and a
    /// non-empty payload.</summary>
    public static bool IsWindowsPath(byte[] blob) =>
        blob.Length > HeaderLength && blob.AsSpan(0, 4).SequenceEqual(Magic) && blob[4] == Version;
}
