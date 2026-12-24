using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace OnlyCue.Core.Media;

/// <summary>
/// The time-based peak + RMS bucket engine (#732): decodes the first audio stream
/// at <see cref="AnalysisSampleRate"/> and accumulates fixed-width buckets.
/// Mirrors Swift <c>WaveformGenerator</c> and its bucket-engine extension
/// (<c>OnlyCue/Media/WaveformGenerator.swift</c>,
/// <c>OnlyCue/Media/WaveformBucketGenerator.swift</c>), over
/// <see cref="IAudioDecoder"/> instead of <c>AVAssetReader</c>.
/// </summary>
public sealed class WaveformGenerator
{
    /// <summary>8 kHz: a 10 ms envelope needs nothing near full fidelity.</summary>
    public const double AnalysisSampleRate = 8000;

    /// <summary>Default bucket width in milliseconds.</summary>
    public const int DefaultBucketMillis = 10;

    public WaveformGenerator(IAudioDecoder decoder)
    {
        Decoder = decoder;
    }

    public IAudioDecoder Decoder { get; }

    /// <summary>Channel indices to keep, ascending, optionally omitting one.</summary>
    public static int[] KeptChannelIndices(int total, int? excluding)
    {
        if (excluding is not { } excluded || excluded < 0 || excluded >= total)
        {
            return Enumerable.Range(0, Math.Max(total, 0)).ToArray();
        }

        return Enumerable.Range(0, total).Where(channel => channel != excluded).ToArray();
    }

    /// <summary>The true channel indices the split view renders as lanes, or
    /// <c>null</c> for mono / no-audio files (no per-channel cache key applies).</summary>
    public int[]? KeptChannelIndices(string path, int? excludingChannel)
    {
        var info = Decoder.Probe(path);
        if (info.ChannelCount <= 1)
        {
            return null;
        }

        var kept = KeptChannelIndices(info.ChannelCount, excludingChannel);
        return kept.Length == 0 ? null : kept;
    }

    /// <summary>Drains <see cref="BucketStream"/> and returns the final snapshot.</summary>
    public async Task<WaveformBucket[]> BucketsAsync(
        string path,
        int bucketMillis = DefaultBucketMillis,
        int? excludingChannel = null,
        CancellationToken cancellationToken = default)
    {
        WaveformBucket[] latest = [];
        await foreach (var snapshot in BucketStream(path, bucketMillis, excludingChannel, cancellationToken).ConfigureAwait(false))
        {
            latest = snapshot;
        }

        return latest;
    }

    /// <summary>
    /// The growing bucket array as decoding progresses — each element is the full
    /// snapshot so far (#729 §6). Decodes on a worker thread; abandoning the
    /// enumeration cancels the decode. A file with no audio yields one flat
    /// envelope of the duration-derived length.
    /// </summary>
    public async IAsyncEnumerable<WaveformBucket[]> BucketStream(
        string path,
        int bucketMillis = DefaultBucketMillis,
        int? excludingChannel = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateUnbounded<WaveformBucket[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var producer = Task.Run(
            () =>
            {
                try
                {
                    Produce(path, bucketMillis, excludingChannel, snapshot => channel.Writer.TryWrite(snapshot), stop.Token);
                    channel.Writer.TryComplete();
                }
                catch (Exception error)
                {
                    channel.Writer.TryComplete(error);
                }
            },
            CancellationToken.None);

        try
        {
            await foreach (var snapshot in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return snapshot;
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One un-normalized bucket array per kept channel, ascending (#720). Mono
    /// files, an out-of-range exclusion, or a collapsed kept set fall back to a
    /// single downmix lane; a file with no audio yields one flat-silence lane.
    /// </summary>
    public Task<WaveformBucket[][]> ChannelBucketsAsync(
        string path,
        int bucketMillis = DefaultBucketMillis,
        int? excludingChannel = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            async () =>
            {
                var info = Decoder.Probe(path);
                if (!info.HasAudio)
                {
                    return new[] { FlatEnvelope(info.Duration, bucketMillis) };
                }

                var kept = KeptChannelIndices(info.ChannelCount, excludingChannel);
                if (info.ChannelCount <= 1 || kept.Length == 0)
                {
                    return new[] { await BucketsAsync(path, bucketMillis, null, cancellationToken).ConfigureAwait(false) };
                }

                return ProduceChannels(path, bucketMillis, info.ChannelCount, kept, cancellationToken);
            },
            cancellationToken);

    private static int FramesPerBucket(int bucketMillis) => Math.Max((int)(AnalysisSampleRate * bucketMillis / 1000), 1);

    private static WaveformBucket[] FlatEnvelope(double duration, int bucketMillis)
    {
        var count = Math.Max((int)Math.Ceiling(Math.Max(duration, 0) * 1000 / bucketMillis), 0);
        return new WaveformBucket[count];
    }

    private void Produce(
        string path, int bucketMillis, int? excludingChannel, Action<WaveformBucket[]> onSnapshot, CancellationToken token)
    {
        var info = Decoder.Probe(path);
        if (!info.HasAudio)
        {
            onSnapshot(FlatEnvelope(info.Duration, bucketMillis));
            return;
        }

        var total = info.ChannelCount;
        int? excluded = excludingChannel is { } x && x >= 0 && x < total && total > 1 ? x : null;
        // Exclusion needs every channel interleaved; otherwise the decoder down-mixes.
        var readerChannels = excluded is null ? 1 : total;
        var accumulator = new BucketAccumulator(FramesPerBucket(bucketMillis));
        foreach (var block in Decoder.ReadBlocks(path, readerChannels, AnalysisSampleRate, null, token))
        {
            token.ThrowIfCancellationRequested();
            for (var frameStart = 0; frameStart + readerChannels <= block.Length; frameStart += readerChannels)
            {
                for (var channel = 0; channel < readerChannels; channel++)
                {
                    if (channel != excluded)
                    {
                        accumulator.AddSample(block[frameStart + channel]);
                    }
                }

                accumulator.EndFrame();
            }

            onSnapshot(accumulator.Snapshot());
        }

        accumulator.FinalizeTail();
        onSnapshot(accumulator.Snapshot());
    }

    private WaveformBucket[][] ProduceChannels(string path, int bucketMillis, int totalChannels, int[] kept, CancellationToken token)
    {
        var accumulators = kept.Select(_ => new BucketAccumulator(FramesPerBucket(bucketMillis))).ToArray();
        foreach (var block in Decoder.ReadBlocks(path, totalChannels, AnalysisSampleRate, null, token))
        {
            token.ThrowIfCancellationRequested();
            for (var frameStart = 0; frameStart + totalChannels <= block.Length; frameStart += totalChannels)
            {
                for (var index = 0; index < kept.Length; index++)
                {
                    accumulators[index].AddSample(block[frameStart + kept[index]]);
                }

                foreach (var accumulator in accumulators)
                {
                    accumulator.EndFrame();
                }
            }
        }

        foreach (var accumulator in accumulators)
        {
            accumulator.FinalizeTail();
        }

        return accumulators.Select(a => a.Snapshot()).ToArray();
    }

    /// <summary>Per-bucket peak (max |sample|) and RMS over all contributing
    /// samples; the time axis counts frames so it is channel-count independent.</summary>
    private sealed class BucketAccumulator(int framesPerBucket)
    {
        private readonly List<WaveformBucket> _buckets = [];
        private int _frameCount;
        private int _sampleCount;
        private float _sumSquares;
        private float _maxAbs;

        public void AddSample(float value)
        {
            _sumSquares += value * value;
            var magnitude = MathF.Abs(value);
            if (magnitude > _maxAbs)
            {
                _maxAbs = magnitude;
            }

            _sampleCount++;
        }

        public void EndFrame()
        {
            _frameCount++;
            if (_frameCount >= framesPerBucket)
            {
                CloseBucket();
            }
        }

        public void FinalizeTail()
        {
            if (_frameCount > 0)
            {
                CloseBucket();
            }
        }

        public WaveformBucket[] Snapshot() => [.. _buckets];

        private void CloseBucket()
        {
            var rms = _sampleCount > 0 ? MathF.Sqrt(_sumSquares / _sampleCount) : 0;
            _buckets.Add(new WaveformBucket(_maxAbs, rms));
            _frameCount = 0;
            _sampleCount = 0;
            _sumSquares = 0;
            _maxAbs = 0;
        }
    }
}
