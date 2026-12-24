using System.Globalization;
using System.Security.Cryptography;

namespace OnlyCue.Core.Media;

/// <summary>
/// On-disk cache of waveform buckets, keyed by a constant-time file fingerprint.
/// Mirrors Swift <c>WaveformCache</c> (<c>OnlyCue/Media/WaveformCache.swift</c>):
/// the v4 file format (little-endian Float32 pairs) and file names are the same,
/// so an entry is portable between platforms.
/// </summary>
public sealed class WaveformCache
{
    /// <summary>The <c>bv</c> filename token (#732/#734).</summary>
    private const int BucketFormatVersion = 4;

    /// <summary>Bytes read from each end of the file for the fingerprint (1 MB).</summary>
    private const int FingerprintChunk = 1 << 20;

    public WaveformCache(string directory)
    {
        Directory = directory;
    }

    /// <summary><c>%LOCALAPPDATA%\OnlyCue\peaks</c> — the Caches-directory twin.</summary>
    public static WaveformCache Shared { get; } = new(System.IO.Path.Combine(CacheRoot(), "peaks"));

    public string Directory { get; }

    public WaveformBucket[]? ReadBuckets(string assetHash, int bucketMillis, int? excludingChannel = null) =>
        Read(BucketEntryPath(assetHash, bucketMillis, excludingChannel));

    public WaveformBucket[]? ReadChannelBuckets(string assetHash, int bucketMillis, int channel) =>
        Read(ChannelBucketEntryPath(assetHash, bucketMillis, channel));

    public void WriteBuckets(IReadOnlyList<WaveformBucket> buckets, string assetHash, int bucketMillis, int? excludingChannel = null) =>
        Write(buckets, BucketEntryPath(assetHash, bucketMillis, excludingChannel));

    public void WriteChannelBuckets(IReadOnlyList<WaveformBucket> buckets, string assetHash, int bucketMillis, int channel) =>
        Write(buckets, ChannelBucketEntryPath(assetHash, bucketMillis, channel));

    /// <summary><c>{hash}-{ms}ms[-xc{N}]-bv4.buckets</c>.</summary>
    public string BucketEntryPath(string assetHash, int bucketMillis, int? excludingChannel = null)
    {
        var suffix = excludingChannel is { } channel ? "-xc" + channel.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return System.IO.Path.Combine(
            Directory,
            string.Create(CultureInfo.InvariantCulture, $"{assetHash}-{bucketMillis}ms{suffix}-bv{BucketFormatVersion}.buckets"));
    }

    /// <summary><c>{hash}-{ms}ms-ch{N}-bv4.buckets</c>.</summary>
    public string ChannelBucketEntryPath(string assetHash, int bucketMillis, int channel) =>
        System.IO.Path.Combine(
            Directory,
            string.Create(CultureInfo.InvariantCulture, $"{assetHash}-{bucketMillis}ms-ch{channel}-bv{BucketFormatVersion}.buckets"));

    /// <summary>
    /// Constant-time fingerprint: SHA-256 over the little-endian UInt64 byte length
    /// followed by the first and last 1 MB (the whole file when it is ≤ 2 MB), as
    /// lowercase hex. Excludes mtime by design; a middle-only difference collides
    /// (the accepted tradeoff of the Swift spec §1).
    /// </summary>
    public static string FastFingerprint(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var size = (ulong)stream.Length;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> sizeBytes = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(sizeBytes, size);
        hasher.AppendData(sizeBytes);

        if (size <= 2UL * FingerprintChunk)
        {
            var all = new byte[size];
            stream.ReadExactly(all);
            hasher.AppendData(all);
        }
        else
        {
            var chunk = new byte[FingerprintChunk];
            stream.ReadExactly(chunk);
            hasher.AppendData(chunk);
            stream.Seek(-FingerprintChunk, SeekOrigin.End);
            stream.ReadExactly(chunk);
            hasher.AppendData(chunk);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    internal static string CacheRoot()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(string.IsNullOrEmpty(local) ? System.IO.Path.GetTempPath() : local, "OnlyCue");
    }

    private static WaveformBucket[]? Read(string path)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        if (data.Length % 8 != 0)
        {
            return null;
        }

        var result = new WaveformBucket[data.Length / 8];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = new WaveformBucket(
                BitConverter.ToSingle(data, index * 8),
                BitConverter.ToSingle(data, (index * 8) + 4));
        }

        return result;
    }

    private void Write(IReadOnlyList<WaveformBucket> buckets, string path)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var data = new byte[buckets.Count * 8];
        for (var index = 0; index < buckets.Count; index++)
        {
            BitConverter.TryWriteBytes(data.AsSpan(index * 8), buckets[index].Peak);
            BitConverter.TryWriteBytes(data.AsSpan((index * 8) + 4), buckets[index].Rms);
        }

        // Atomic, like `Data.write(options: .atomic)`.
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}
