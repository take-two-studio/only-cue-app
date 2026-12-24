using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformBucketGeneratorTests.swift</c>. The
/// Swift tests decode a WAV through <c>AVAssetReader</c>; here the same signals go
/// through <see cref="InMemoryAudioDecoder"/>, and the Windows platform tests run
/// the real Media Foundation decoder against files.</summary>
public sealed class WaveformBucketGeneratorTests
{
    private readonly InMemoryAudioDecoder _decoder = new();

    private WaveformGenerator Generator => new(_decoder);

    [Fact]
    public async Task Buckets_CountIsCeilOfDurationOverBucketWidth()
    {
        var path = _decoder.AddMono(TestSignals.Sine(2, 440));

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);

        Assert.InRange(buckets.Length, 199, 201);
    }

    [Fact]
    public async Task Buckets_FinerWidthYieldsMoreBuckets()
    {
        var path = _decoder.AddMono(TestSignals.Sine(1, 440));

        var coarse = await Generator.BucketsAsync(path, bucketMillis: 20);
        var fine = await Generator.BucketsAsync(path, bucketMillis: 5);

        Assert.InRange(coarse.Length, 49, 51);
        Assert.InRange(fine.Length, 199, 201);
    }

    [Fact]
    public async Task Buckets_PeakIsAtLeastRms()
    {
        var path = _decoder.AddMono(TestSignals.Sine(1, 440));

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);

        Assert.NotEmpty(buckets);
        Assert.All(buckets, bucket => Assert.True(bucket.Peak >= bucket.Rms));
    }

    [Fact]
    public async Task Buckets_CapturePeakAndRmsSeparately()
    {
        var path = _decoder.AddMono(TestSignals.Sine(2, 200, amplitude: 1.0));

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);
        var mid = buckets[buckets.Length / 2];

        Assert.Equal(1.0, mid.Peak, 0.1);
        Assert.Equal(0.707, mid.Rms, 0.1);
        Assert.True(mid.Peak > mid.Rms * 1.2);
    }

    [Fact]
    public async Task Buckets_AreUnnormalized()
    {
        var path = _decoder.AddMono(TestSignals.Sine(1, 440, amplitude: 0.2));

        var maxPeak = (await Generator.BucketsAsync(path, bucketMillis: 10)).Max(b => b.Peak);

        Assert.True(maxPeak < 0.4);
        Assert.True(maxPeak > 0.1);
    }

    [Fact]
    public async Task Buckets_Silence_IsZero()
    {
        var path = _decoder.AddMono(TestSignals.Silence(1));

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);

        Assert.Equal(0, buckets.Max(b => b.Peak), 0.001);
        Assert.Equal(0, buckets.Max(b => b.Rms), 0.001);
    }

    [Fact]
    public async Task Buckets_NoAudioTrack_IsAFlatEnvelopeOfTheDuration()
    {
        var path = _decoder.AddNoAudio(duration: 2);

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);

        Assert.Equal(200, buckets.Length);
        Assert.All(buckets, bucket => Assert.Equal(new WaveformBucket(0, 0), bucket));
    }

    [Fact]
    public async Task BucketStream_YieldsProgressively_AndFinalMatchesCollect()
    {
        var path = _decoder.AddMono(TestSignals.Sine(3, 440));

        var emissions = new List<int>();
        WaveformBucket[] last = [];
        await foreach (var snapshot in Generator.BucketStream(path, bucketMillis: 10))
        {
            emissions.Add(snapshot.Length);
            last = snapshot;
        }

        Assert.Equal(emissions.Order(), emissions);
        Assert.True(emissions.Count > 1);
        var collected = await Generator.BucketsAsync(path, bucketMillis: 10);
        Assert.Equal(collected.Length, last.Length);
    }

    [Fact]
    public async Task BucketStream_Cancellation_StopsWithoutError()
    {
        var path = _decoder.AddMono(TestSignals.Sine(3, 440));

        await foreach (var snapshot in Generator.BucketStream(path, bucketMillis: 10))
        {
            Assert.True(snapshot.Length >= 0);
            break;
        }
    }

    [Fact]
    public async Task BucketStream_ExcludingAChannel_DropsItFromTheEnvelope()
    {
        var music = TestSignals.Sine(1, 440, amplitude: 0.1);
        var ltc = TestSignals.Fill(1, TestSignals.SampleRate, f => Math.Sin(2 * Math.PI * 1000 * f / TestSignals.SampleRate) >= 0 ? 1.0 : -1.0);
        var path = _decoder.Add([music, ltc], TestSignals.SampleRate);

        var musicOnly = await Generator.BucketsAsync(path, bucketMillis: 10, excludingChannel: 1);
        var all = await Generator.BucketsAsync(path, bucketMillis: 10);

        Assert.True(musicOnly.Max(b => b.Peak) < 0.2, "the LTC square must not reach the music-only envelope");
        Assert.True(all.Max(b => b.Peak) > musicOnly.Max(b => b.Peak));
    }

    [Fact]
    public async Task ChannelBuckets_ReturnsOnePerMusicChannel_ExcludingLtc()
    {
        var music = TestSignals.Sine(1, 440, amplitude: 0.1);
        var ltc = TestSignals.Fill(1, TestSignals.SampleRate, f => Math.Sin(2 * Math.PI * 1000 * f / TestSignals.SampleRate) >= 0 ? 1.0 : -1.0);
        var path = _decoder.Add([music, ltc], TestSignals.SampleRate);

        var musicOnly = await Generator.ChannelBucketsAsync(path, bucketMillis: 10, excludingChannel: 1);
        Assert.Single(musicOnly);
        Assert.NotEmpty(musicOnly[0]);

        var both = await Generator.ChannelBucketsAsync(path, bucketMillis: 10, excludingChannel: null);
        Assert.Equal(2, both.Length);
        Assert.Equal(both[0].Length, both[1].Length);
        Assert.True(both[1].Max(b => b.Peak) > both[0].Max(b => b.Peak));
    }

    [Fact]
    public async Task ChannelBuckets_Mono_ReturnsSingleDownmixLane()
    {
        var path = _decoder.AddMono(TestSignals.Sine(1, 440));

        var lanes = await Generator.ChannelBucketsAsync(path, bucketMillis: 10, excludingChannel: null);

        Assert.Single(lanes);
        Assert.NotEmpty(lanes[0]);
    }

    [Fact]
    public void KeptChannelIndices_OmitsTheExcludedChannel()
    {
        Assert.Equal([0, 2], WaveformGenerator.KeptChannelIndices(3, 1));
        Assert.Equal([0, 1, 2], WaveformGenerator.KeptChannelIndices(3, null));
        Assert.Equal([0, 1, 2], WaveformGenerator.KeptChannelIndices(3, 7));
    }

    [Fact]
    public void KeptChannelIndices_ForAFile_IsNullForMono()
    {
        var mono = _decoder.AddMono(TestSignals.Silence(0.1));
        var stereo = _decoder.Add([TestSignals.Silence(0.1), TestSignals.Silence(0.1)], TestSignals.SampleRate);

        Assert.Null(Generator.KeptChannelIndices(mono, null));
        Assert.Equal([0], Generator.KeptChannelIndices(stereo, 1)!);
    }

    /// <summary>The end-to-end half of <c>WaveformClickAlignmentTests</c>: a click at
    /// exactly 10.000 s lands in the column the playhead maps 10 s to.</summary>
    [Fact]
    public async Task EndToEnd_ClickColumnX_MatchesPlayheadXAtClickTime()
    {
        var path = _decoder.AddMono(TestSignals.Click(20, 10));
        const double width = 800;
        const double duration = 20;

        var buckets = await Generator.BucketsAsync(path, bucketMillis: 10);
        var columns = WaveformPeakBucketer.Bucket(buckets.Select(b => b.Peak).ToArray(), (int)width);
        var argmax = Array.IndexOf(columns, columns.Max());
        var clickX = WaveformViewGeometry.ColumnX(argmax, columns.Length, width);
        var playheadX = WaveformColumnAlignmentTests.PlayheadX(10, width, duration);

        Assert.Equal(playheadX, clickX, width / columns.Length);
    }
}
