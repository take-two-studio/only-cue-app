using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformCacheTests.swift</c>.</summary>
public sealed class WaveformCacheTests : IDisposable
{
    private readonly List<string> _paths = [];

    public void Dispose()
    {
        foreach (var path in _paths)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    // MARK: - fast fingerprint (#731)

    [Fact]
    public void FastFingerprint_IsStableForSameContents()
    {
        var path = MakeRawFile(TestWav.Mono(TestSignals.Silence(1), TestSignals.SampleRate));

        var first = WaveformCache.FastFingerprint(path);
        var second = WaveformCache.FastFingerprint(path);

        Assert.Equal(first, second);
        Assert.NotEmpty(first);
    }

    [Fact]
    public void FastFingerprint_DiffersAcrossDifferentContents()
    {
        var a = MakeRawFile(TestWav.Mono(new float[44_100], 44_100));
        var b = MakeRawFile(TestWav.Mono(TestSignals.Sine(1, 440, 44_100), 44_100));

        Assert.NotEqual(WaveformCache.FastFingerprint(a), WaveformCache.FastFingerprint(b));
    }

    [Fact]
    public void FastFingerprint_IndependentOfModificationTime()
    {
        var path = MakeRawFile(Enumerable.Range(0, 4096).Select(i => (byte)(i & 0xFF)).ToArray());

        var before = WaveformCache.FastFingerprint(path);
        File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch);
        var after = WaveformCache.FastFingerprint(path);

        Assert.Equal(before, after);
    }

    [Fact]
    public void FastFingerprint_IgnoresMiddleBytes()
    {
        var a = MakeRawFile(HeadMiddleTail(0xAA));
        var b = MakeRawFile(HeadMiddleTail(0xBB));

        Assert.Equal(WaveformCache.FastFingerprint(a), WaveformCache.FastFingerprint(b));
    }

    [Fact]
    public void FastFingerprint_DiffersWhenSizeDiffers()
    {
        const int chunk = 1 << 20;
        var a = MakeRawFile(HeadMiddleTail(0x00, chunk));
        var b = MakeRawFile(HeadMiddleTail(0x00, 2 * chunk));

        Assert.NotEqual(WaveformCache.FastFingerprint(a), WaveformCache.FastFingerprint(b));
    }

    /// <summary>Pins the exact fingerprint formula (little-endian UInt64 size, then
    /// the whole small file, SHA-256, lowercase hex) so a cache written by either
    /// platform names the same entry.</summary>
    [Fact]
    public void FastFingerprint_MatchesTheSwiftFormula_ForASmallFile()
    {
        byte[] content = [1, 2, 3];
        var path = MakeRawFile(content);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            [.. BitConverter.GetBytes((ulong)3), .. content]));

        Assert.Equal(expected, WaveformCache.FastFingerprint(path));
    }

    // MARK: - Bucket cache v4 (#732)

    [Fact]
    public void Buckets_WriteThenRead_RoundTrips()
    {
        var cache = MakeIsolatedCache();
        WaveformBucket[] buckets = [new(0.9f, 0.6f), new(0.2f, 0.1f), new(1.0f, 0.707f)];

        cache.WriteBuckets(buckets, "h", 10);

        Assert.Equal(buckets, cache.ReadBuckets("h", 10));
    }

    [Fact]
    public void ReadBuckets_Missing_ReturnsNull() => Assert.Null(MakeIsolatedCache().ReadBuckets("nope", 10));

    [Fact]
    public void ReadBuckets_ExclusionAndChannelKeys_RoundTripWithoutCollision()
    {
        var cache = MakeIsolatedCache();
        WaveformBucket[] downmix = [new(0.9f, 0.5f)];
        WaveformBucket[] musicOnly = [new(0.4f, 0.2f)];
        WaveformBucket[] channel0 = [new(0.1f, 0.05f)];

        cache.WriteBuckets(downmix, "h", 10, excludingChannel: null);
        cache.WriteBuckets(musicOnly, "h", 10, excludingChannel: 1);
        cache.WriteChannelBuckets(channel0, "h", 10, channel: 0);

        Assert.Equal(downmix, cache.ReadBuckets("h", 10, excludingChannel: null));
        Assert.Equal(musicOnly, cache.ReadBuckets("h", 10, excludingChannel: 1));
        Assert.Equal(channel0, cache.ReadChannelBuckets("h", 10, channel: 0));
    }

    [Fact]
    public void Buckets_StoreUnnormalizedVerbatim()
    {
        var cache = MakeIsolatedCache();
        WaveformBucket[] buckets = [new(0.25f, 0.18f)];

        cache.WriteBuckets(buckets, "q", 10);

        Assert.Equal(buckets[0], cache.ReadBuckets("q", 10)![0]);
    }

    [Fact]
    public void BucketEntryPath_DifferentBucketMillis_Differ()
    {
        var cache = MakeIsolatedCache();
        Assert.NotEqual(cache.BucketEntryPath("h", 10), cache.BucketEntryPath("h", 5));
    }

    [Fact]
    public void BucketEntryPath_ExcludingChannelAndChannel_AreDistinct()
    {
        var cache = MakeIsolatedCache();
        var baseline = cache.BucketEntryPath("h", 10, excludingChannel: null);
        var xc1 = cache.BucketEntryPath("h", 10, excludingChannel: 1);
        var ch1 = cache.ChannelBucketEntryPath("h", 10, channel: 1);
        Assert.NotEqual(baseline, xc1);
        Assert.NotEqual(baseline, ch1);
        Assert.NotEqual(xc1, ch1);
    }

    /// <summary>The file names are the Swift ones, so a cache directory is portable.</summary>
    [Fact]
    public void BucketEntryPath_UsesTheSwiftFileNames()
    {
        var cache = MakeIsolatedCache();
        Assert.Equal("h-10ms-bv4.buckets", Path.GetFileName(cache.BucketEntryPath("h", 10)));
        Assert.Equal("h-10ms-xc1-bv4.buckets", Path.GetFileName(cache.BucketEntryPath("h", 10, 1)));
        Assert.Equal("h-10ms-ch0-bv4.buckets", Path.GetFileName(cache.ChannelBucketEntryPath("h", 10, 0)));
    }

    [Fact]
    public void ReadBuckets_CorruptLength_ReturnsNull()
    {
        var cache = MakeIsolatedCache();
        Directory.CreateDirectory(cache.Directory);
        File.WriteAllBytes(cache.BucketEntryPath("h", 10), [0x01, 0x02, 0x03]);

        Assert.Null(cache.ReadBuckets("h", 10));
    }

    private WaveformCache MakeIsolatedCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), "waveform-cache-test-" + Guid.NewGuid().ToString("N"));
        _paths.Add(directory);
        return new WaveformCache(directory);
    }

    private string MakeRawFile(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "fingerprint-test-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, bytes);
        _paths.Add(path);
        return path;
    }

    private static byte[] HeadMiddleTail(byte middle, int middleCount = 1 << 20)
    {
        const int chunk = 1 << 20;
        var data = new byte[chunk + middleCount + chunk];
        Array.Fill(data, (byte)0x01, 0, chunk);
        Array.Fill(data, middle, chunk, middleCount);
        Array.Fill(data, (byte)0x02, chunk + middleCount, chunk);
        return data;
    }
}
