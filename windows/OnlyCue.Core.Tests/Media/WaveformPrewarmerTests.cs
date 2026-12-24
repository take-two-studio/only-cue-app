using OnlyCue.Core.Document;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformPrewarmerTests.swift</c>. Bookmark
/// resolution is a Services concern on Windows (spec W3), so the prewarmer takes a
/// path resolver; the file is real (it is fingerprinted) and its PCM is served by
/// <see cref="InMemoryAudioDecoder"/>.</summary>
public sealed class WaveformPrewarmerTests : IDisposable
{
    private readonly InMemoryAudioDecoder _decoder = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "prewarm-test-" + Guid.NewGuid().ToString("N"));
    private readonly WaveformCache _cache;

    public WaveformPrewarmerTests()
    {
        Directory.CreateDirectory(_root);
        _cache = new WaveformCache(Path.Combine(_root, "peaks"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (MediaItem Item, string Path) MakeItem(float[] samples)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".wav");
        File.WriteAllBytes(path, TestWav.Mono(samples, TestSignals.SampleRate));
        _decoder.Add([samples], TestSignals.SampleRate, path);
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = Path.GetFileName(path), Kind = MediaKind.Audio, Duration = 1 },
        };
        return (item, path);
    }

    private WaveformPrewarmer MakePrewarmer(IReadOnlyDictionary<Guid, string> paths) =>
        new(new WaveformGenerator(_decoder), _cache, new WaveformBucketCoordinator(), item => paths.GetValueOrDefault(item.Id));

    [Fact]
    public async Task Prewarm_PopulatesBucketCache_ForNewItems()
    {
        var (item, path) = MakeItem(TestSignals.Sine(1, 440));
        var bucketMillis = WaveformPrewarmer.DefaultBucketMillis;
        var hash = WaveformCache.FastFingerprint(path);
        Assert.Null(_cache.ReadBuckets(hash, bucketMillis));

        await MakePrewarmer(new Dictionary<Guid, string> { [item.Id] = path }).PrewarmAsync([item], bucketMillis);

        var cached = _cache.ReadBuckets(hash, bucketMillis);
        Assert.NotNull(cached);
        Assert.InRange(cached.Length, 99, 101);
    }

    [Fact]
    public async Task Prewarm_CacheHit_IsANoOp()
    {
        var (item, path) = MakeItem(TestSignals.Sine(1, 440));
        var prewarmer = MakePrewarmer(new Dictionary<Guid, string> { [item.Id] = path });
        var bucketMillis = WaveformPrewarmer.DefaultBucketMillis;

        await prewarmer.PrewarmAsync([item], bucketMillis);
        var entry = _cache.BucketEntryPath(WaveformCache.FastFingerprint(path), bucketMillis);
        var firstWrite = File.GetLastWriteTimeUtc(entry);
        var readsAfterFirst = _decoder.ReadCount;

        await Task.Delay(50);
        await prewarmer.PrewarmAsync([item], bucketMillis);

        Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(entry));
        Assert.Equal(readsAfterFirst, _decoder.ReadCount);
    }

    [Fact]
    public async Task Prewarm_SwallowsUnresolvableAndUndecodableItems()
    {
        var (good, goodPath) = MakeItem(TestSignals.Sine(1, 440));
        var missing = new MediaItem { Id = Guid.NewGuid() };
        var garbagePath = Path.Combine(_root, "garbage.txt");
        File.WriteAllText(garbagePath, "not audio");
        var garbage = new MediaItem { Id = Guid.NewGuid() };

        await MakePrewarmer(new Dictionary<Guid, string> { [good.Id] = goodPath, [garbage.Id] = garbagePath })
            .PrewarmAsync([missing, garbage, good]);

        Assert.NotNull(_cache.ReadBuckets(WaveformCache.FastFingerprint(goodPath), WaveformPrewarmer.DefaultBucketMillis));
    }
}

/// <summary>Pins the foreground load path that <c>WaveformContainer.load()</c> runs
/// in Swift (cache hit → no decode; miss → stream, then cache; split lanes keyed by
/// the true channel index).</summary>
public sealed class WaveformLoaderTests : IDisposable
{
    private readonly InMemoryAudioDecoder _decoder = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loader-test-" + Guid.NewGuid().ToString("N"));
    private readonly WaveformCache _cache;

    public WaveformLoaderTests()
    {
        Directory.CreateDirectory(_root);
        _cache = new WaveformCache(Path.Combine(_root, "peaks"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string MakeFile(float[][] channels)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".wav");
        File.WriteAllBytes(path, TestWav.Write(channels, TestSignals.SampleRate));
        _decoder.Add(channels, TestSignals.SampleRate, path);
        return path;
    }

    private WaveformLoader MakeLoader() => new(new WaveformGenerator(_decoder), _cache, new WaveformBucketCoordinator());

    [Fact]
    public async Task Load_Miss_StreamsProgressThenCaches()
    {
        var path = MakeFile([TestSignals.Sine(2, 440)]);
        var progress = new List<int>();

        var result = await MakeLoader().LoadAsync(path, excludingChannel: null, splitChannels: false, onProgress: b => progress.Add(b.Length));

        Assert.InRange(result.Buckets.Length, 199, 201);
        Assert.Null(result.Lanes);
        Assert.NotNull(_cache.ReadBuckets(WaveformCache.FastFingerprint(path), WaveformGenerator.DefaultBucketMillis));
    }

    [Fact]
    public async Task Load_Hit_DoesNotDecode()
    {
        var path = MakeFile([TestSignals.Sine(1, 440)]);
        var loader = MakeLoader();
        await loader.LoadAsync(path, null, false);
        var reads = _decoder.ReadCount;

        var again = await loader.LoadAsync(path, null, false);

        Assert.Equal(reads, _decoder.ReadCount);
        Assert.NotEmpty(again.Buckets);
    }

    [Fact]
    public async Task Load_Split_ReturnsOneLanePerKeptChannel_AndCachesEachByItsTrueIndex()
    {
        var path = MakeFile([TestSignals.Sine(1, 440, amplitude: 0.1), TestSignals.Sine(1, 220), TestSignals.Sine(1, 330)]);

        var result = await MakeLoader().LoadAsync(path, excludingChannel: 1, splitChannels: true);

        Assert.NotNull(result.Lanes);
        Assert.Equal(2, result.Lanes.Length);
        var hash = WaveformCache.FastFingerprint(path);
        Assert.NotNull(_cache.ReadChannelBuckets(hash, WaveformGenerator.DefaultBucketMillis, 0));
        Assert.NotNull(_cache.ReadChannelBuckets(hash, WaveformGenerator.DefaultBucketMillis, 2));
        Assert.Null(_cache.ReadChannelBuckets(hash, WaveformGenerator.DefaultBucketMillis, 1));
    }

    [Fact]
    public async Task Load_ReportsTheDuration()
    {
        var path = MakeFile([TestSignals.Sine(3, 440)]);

        var result = await MakeLoader().LoadAsync(path, null, false);

        Assert.Equal(3, result.Duration, 0.01);
    }
}
