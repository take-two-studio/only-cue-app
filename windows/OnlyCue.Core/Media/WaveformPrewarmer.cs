using OnlyCue.Core.Document;

namespace OnlyCue.Core.Media;

/// <summary>
/// Best-effort background cache warming so the first click on a freshly imported
/// item hits a populated bucket cache (#733), with bounded concurrency. Mirrors
/// Swift <c>WaveformPrewarmer</c> (<c>OnlyCue/Media/WaveformPrewarmer.swift</c>).
/// Media resolution (Swift's <c>Bookmarks.resolve</c>) is injected: on Windows it is
/// the Services media-path resolver (spec W3). Failures are swallowed.
/// </summary>
public sealed class WaveformPrewarmer
{
    public const int DefaultBucketMillis = WaveformGenerator.DefaultBucketMillis;

    /// <summary>Max files decoded at once.</summary>
    public const int MaxConcurrent = 3;

    private readonly WaveformGenerator _generator;
    private readonly WaveformCache _cache;
    private readonly WaveformBucketCoordinator _coordinator;
    private readonly Func<MediaItem, string?> _resolvePath;

    public WaveformPrewarmer(
        WaveformGenerator generator,
        WaveformCache cache,
        WaveformBucketCoordinator coordinator,
        Func<MediaItem, string?> resolvePath)
    {
        _generator = generator;
        _cache = cache;
        _coordinator = coordinator;
        _resolvePath = resolvePath;
    }

    public async Task PrewarmAsync(
        IEnumerable<MediaItem> items, int bucketMillis = DefaultBucketMillis, CancellationToken cancellationToken = default)
    {
        using var gate = new SemaphoreSlim(MaxConcurrent);
        var tasks = items.Select(async item =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await Task.Run(() => PrewarmOneAsync(item, bucketMillis, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task PrewarmOneAsync(MediaItem item, int bucketMillis, CancellationToken cancellationToken)
    {
        try
        {
            if (_resolvePath(item) is not { } path || !File.Exists(path))
            {
                return;
            }

            var hash = WaveformCache.FastFingerprint(path);
            if (_cache.ReadBuckets(hash, bucketMillis) is not null)
            {
                return;
            }

            var key = WaveformBucketCoordinator.CacheKey(hash, path, bucketMillis, null);
            WaveformBucket[] latest = [];
            await foreach (var snapshot in _coordinator
                .Stream(key, token => _generator.BucketStream(path, bucketMillis, null, token), cancellationToken)
                .ConfigureAwait(false))
            {
                latest = snapshot;
            }

            if (latest.Length > 0)
            {
                _cache.WriteBuckets(latest, hash, bucketMillis);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Best-effort: the foreground load path surfaces real failures.
        }
    }
}

/// <summary>The result of <see cref="WaveformLoader.LoadAsync"/>.</summary>
public sealed record WaveformLoadResult(WaveformBucket[] Buckets, WaveformBucket[][]? Lanes, double Duration);

/// <summary>
/// The foreground waveform load — the platform-free body of Swift
/// <c>WaveformContainer.load()</c> plus its <c>+Buckets</c> / <c>+Lanes</c> extensions:
/// fingerprint, bucket-cache hit, otherwise a coordinator-shared progressive stream
/// (repainted at most every 16 ms) that is cached when done, and, with split
/// channels on, one lane per kept channel cached under its true channel index.
/// </summary>
public sealed class WaveformLoader
{
    /// <summary>Minimum spacing between progress repaints.</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(16);

    private readonly WaveformGenerator _generator;
    private readonly WaveformCache _cache;
    private readonly WaveformBucketCoordinator _coordinator;

    public WaveformLoader(WaveformGenerator generator, WaveformCache cache, WaveformBucketCoordinator coordinator)
    {
        _generator = generator;
        _cache = cache;
        _coordinator = coordinator;
    }

    /// <summary>Loads the waveform for <paramref name="path"/>. <paramref name="onProgress"/>
    /// receives partial snapshots on a worker thread (marshal to the UI yourself).
    /// Throws <see cref="AudioDecodeException"/> when the file cannot be decoded.</summary>
    public async Task<WaveformLoadResult> LoadAsync(
        string path,
        int? excludingChannel,
        bool splitChannels,
        Action<WaveformBucket[]>? onProgress = null,
        int bucketMillis = WaveformGenerator.DefaultBucketMillis,
        CancellationToken cancellationToken = default)
    {
        var hash = await Task.Run(() => TryFingerprint(path), cancellationToken).ConfigureAwait(false);
        var duration = _generator.Decoder.Probe(path).Duration;

        WaveformBucket[] buckets;
        if (hash is not null && _cache.ReadBuckets(hash, bucketMillis, excludingChannel) is { } cached)
        {
            buckets = cached;
        }
        else
        {
            buckets = await StreamAsync(path, hash, excludingChannel, bucketMillis, onProgress, cancellationToken).ConfigureAwait(false);
            if (hash is not null && buckets.Length > 0)
            {
                _cache.WriteBuckets(buckets, hash, bucketMillis, excludingChannel);
            }
        }

        var lanes = splitChannels
            ? await LoadLanesAsync(path, hash, excludingChannel, bucketMillis, cancellationToken).ConfigureAwait(false)
            : null;
        return new WaveformLoadResult(buckets, lanes, duration);
    }

    private async Task<WaveformBucket[]> StreamAsync(
        string path, string? hash, int? excludingChannel, int bucketMillis, Action<WaveformBucket[]>? onProgress, CancellationToken token)
    {
        var key = WaveformBucketCoordinator.CacheKey(hash, path, bucketMillis, excludingChannel);
        WaveformBucket[] latest = [];
        var lastPaint = DateTime.MinValue;
        await foreach (var snapshot in _coordinator
            .Stream(key, t => _generator.BucketStream(path, bucketMillis, excludingChannel, t), token)
            .ConfigureAwait(false))
        {
            latest = snapshot;
            var now = DateTime.UtcNow;
            if (onProgress is not null && now - lastPaint >= ProgressInterval)
            {
                onProgress(snapshot);
                lastPaint = now;
            }
        }

        return latest;
    }

    private async Task<WaveformBucket[][]> LoadLanesAsync(
        string path, string? hash, int? excludingChannel, int bucketMillis, CancellationToken token)
    {
        var kept = _generator.KeptChannelIndices(path, excludingChannel);
        if (hash is not null && kept is not null)
        {
            var cached = kept.Select(channel => _cache.ReadChannelBuckets(hash, bucketMillis, channel)).ToArray();
            if (cached.All(lane => lane is not null))
            {
                return cached!;
            }
        }

        var generated = await _generator.ChannelBucketsAsync(path, bucketMillis, excludingChannel, token).ConfigureAwait(false);
        if (hash is not null && kept is not null && kept.Length == generated.Length)
        {
            for (var index = 0; index < kept.Length; index++)
            {
                _cache.WriteChannelBuckets(generated[index], hash, bucketMillis, kept[index]);
            }
        }

        return generated;
    }

    private static string? TryFingerprint(string path)
    {
        try
        {
            return WaveformCache.FastFingerprint(path);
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
}
