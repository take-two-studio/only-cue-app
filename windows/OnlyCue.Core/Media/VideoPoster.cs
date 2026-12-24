using System.Buffers.Binary;
using System.Globalization;

namespace OnlyCue.Core.Media;

/// <summary>Errors from poster extraction. Mirrors Swift <c>VideoPosterError</c>.</summary>
public sealed class VideoPosterException : Exception
{
    public VideoPosterException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Extracts one representative frame of a video as PNG bytes. The platform
/// half of Swift <c>VideoPosterGenerator</c>; the Windows implementation is
/// <c>OnlyCue.Platform.Windows.Media.WindowsVideoPosterGenerator</c>.
/// </summary>
public interface IVideoPosterGenerator
{
    /// <summary>PNG bytes of the frame at <see cref="VideoPosterGenerator.CaptureTimeSeconds"/>,
    /// the larger edge capped at <paramref name="maxPixelSize"/>. Throws
    /// <see cref="VideoPosterException"/> on any failure (no video track, undecodable).</summary>
    Task<byte[]> PosterAsync(string path, int maxPixelSize = VideoPosterGenerator.DefaultMaxPixelSize, CancellationToken cancellationToken = default);
}

/// <summary>The pure half of Swift <c>VideoPosterGenerator</c>
/// (<c>OnlyCue/Media/VideoPosterGenerator.swift</c>).</summary>
public static class VideoPosterGenerator
{
    public const int DefaultMaxPixelSize = 512;

    /// <summary>10 % into the clip (skips a likely-black lead-in), clamped ≥ 0.</summary>
    public static double CaptureTimeSeconds(double durationSeconds) => Math.Max(durationSeconds, 0) * 0.1;
}

/// <summary>
/// PNG disk cache for poster frames, keyed by the source file's fast fingerprint
/// plus the max pixel size. Mirrors Swift <c>VideoPosterCache</c>
/// (<c>OnlyCue/Media/VideoPosterCache.swift</c>), storing the PNG bytes as-is.
/// </summary>
public sealed class VideoPosterCache
{
    public VideoPosterCache(string directory)
    {
        Directory = directory;
    }

    /// <summary><c>%LOCALAPPDATA%\OnlyCue\posters</c>.</summary>
    public static VideoPosterCache Shared { get; } = new(Path.Combine(WaveformCache.CacheRoot(), "posters"));

    public string Directory { get; }

    /// <summary>The cached PNG, or <c>null</c> on a miss or a file that is not a PNG.</summary>
    public byte[]? Read(string assetHash, int maxPixelSize)
    {
        try
        {
            var data = File.ReadAllBytes(EntryPath(assetHash, maxPixelSize));
            return PngImageInfo.TryReadSize(data, out _, out _) ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Write(byte[] png, string assetHash, int maxPixelSize)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = EntryPath(assetHash, maxPixelSize);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, png);
        File.Move(temp, path, overwrite: true);
    }

    private string EntryPath(string assetHash, int maxPixelSize) =>
        Path.Combine(Directory, string.Create(CultureInfo.InvariantCulture, $"{assetHash}-{maxPixelSize}.png"));
}

/// <summary>Reads a PNG's pixel size from its IHDR chunk.</summary>
public static class PngImageInfo
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool TryReadSize(ReadOnlySpan<byte> png, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (png.Length < 24 || !png[..8].SequenceEqual(Signature) || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        width = BinaryPrimitives.ReadInt32BigEndian(png[16..]);
        height = BinaryPrimitives.ReadInt32BigEndian(png[20..]);
        return width > 0 && height > 0;
    }
}

/// <summary>
/// Output-latency compensation (#611): the pure frame → seconds math of Swift
/// <c>AudioOutputLatency</c> (<c>OnlyCue/Media/AudioOutputLatency.swift</c>). The live
/// query is <c>OnlyCue.Platform.Windows.Media.WasapiAudioOutputLatency</c>.
/// </summary>
public static class AudioOutputLatency
{
    /// <summary>Upper bound of a sane latency report — a garbage value must never
    /// yank the playhead around.</summary>
    public const double MaximumSeconds = 0.5;

    public static double Seconds(
        uint deviceLatencyFrames,
        uint safetyOffsetFrames,
        uint bufferFrames,
        uint streamLatencyFrames,
        double sampleRate)
    {
        if (!(sampleRate > 0))
        {
            return 0;
        }

        var total = (double)deviceLatencyFrames + safetyOffsetFrames + bufferFrames + streamLatencyFrames;
        return total / sampleRate;
    }

    /// <summary>Clamps a raw report to <c>[0, 0.5]</c> (NaN reads as 0).</summary>
    public static double Clamped(double rawSeconds) =>
        double.IsNaN(rawSeconds) ? 0 : Math.Min(Math.Max(rawSeconds, 0), MaximumSeconds);
}
