using OnlyCue.Core;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Tempo;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>The Media Foundation half of the Swift <c>AVAssetReader</c> tests:
/// <c>AudioSampleReaderTests</c>, <c>WaveformBucketGeneratorTests</c>,
/// <c>WaveformClickAlignmentTests</c> (end-to-end) and the file-backed cases of
/// <c>LTCAudioReaderTests</c>, against WAVs written by NAudio and the shipped fixtures.</summary>
public sealed class MediaFoundationDecoderTests : IDisposable
{
    private readonly TempWavs _wavs = new();
    private readonly MediaFoundationAudioDecoder _decoder = new();

    public void Dispose() => _wavs.Dispose();

    private static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate) =>
        Timecode.Create(h, m, s, f, rate) ?? throw new ArgumentException("bad tc");

    [Fact]
    public void Probe_ReadsChannelsRateAndDuration_OfAWav()
    {
        var path = _wavs.Write([TempWavs.Sine(2, 440), TempWavs.Sine(2, 220)], 48_000);

        var info = _decoder.Probe(path);

        Assert.Equal(2, info.ChannelCount);
        Assert.Equal(48_000, info.SampleRate);
        Assert.Equal(2.0, info.Duration, 0.01);
    }

    [Fact]
    public void Probe_ReadsTheShippedStereoFixture()
    {
        var info = _decoder.Probe(Fixtures.ToneStereo60s);

        Assert.Equal(2, info.ChannelCount);
        Assert.Equal(60, info.Duration, 0.5);
    }

    [Fact]
    public void Probe_ASixChannelWav_KeepsEveryChannel()
    {
        var tone = TempWavs.Sine(0.5, 440);
        var path = _wavs.Write([tone, tone, tone, tone, tone, tone], 48_000);

        Assert.Equal(6, _decoder.Probe(path).ChannelCount);
    }

    [Fact]
    public void Probe_NonMedia_ThrowsReaderFailed()
    {
        var error = Assert.Throws<AudioDecodeException>(() => _decoder.Probe(_wavs.Text("definitely not audio")));
        Assert.Equal(AudioDecodeError.ReaderFailed, error.Error);
    }

    [Fact]
    public void Probe_TheVideoFixture_ReportsItsDuration()
    {
        var info = _decoder.Probe(Fixtures.SilentVideo90s);

        Assert.Equal(90, info.Duration, 1.0);
    }

    [Fact]
    public async Task ReadMonoSamples_RoundTripsAWrittenFile()
    {
        var path = _wavs.Mono(TempWavs.Sine(2.0, 440));

        var read = await new AudioSampleReader(_decoder).ReadMonoSamplesAsync(path);

        Assert.InRange(read.Length, 96_000 - 256, 96_000 + 256);
        Assert.Contains(read, v => MathF.Abs(v) > 0.5f);
    }

    [Fact]
    public async Task ReadMonoSamples_RangeReadsOnlyThatSpan()
    {
        var path = _wavs.Mono(TempWavs.Sine(4.0, 440));

        var read = await new AudioSampleReader(_decoder).ReadMonoSamplesAsync(path, new AudioTimeRange(1.0, 2.0));

        Assert.InRange(read.Length, 48_000 - 2_400, 48_000 + 2_400);
    }

    [Fact]
    public async Task ReadMonoSamples_ResamplesTo48k()
    {
        var path = _wavs.Write([TempWavs.Sine(2.0, 440, 44_100)], 44_100);

        var read = await new AudioSampleReader(_decoder).ReadMonoSamplesAsync(path);

        Assert.InRange(read.Length, 96_000 - 512, 96_000 + 512);
    }

    [Fact]
    public async Task ReadMonoSamples_NonMediaFile_Throws() =>
        await Assert.ThrowsAsync<AudioDecodeException>(() => new AudioSampleReader(_decoder).ReadMonoSamplesAsync(_wavs.Text("not audio")));

    [Fact]
    public async Task ReadMonoSamples_Cancelled_Throws()
    {
        var path = _wavs.Mono(TempWavs.Sine(2.0, 440));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AudioSampleReader(_decoder).ReadMonoSamplesAsync(path, null, cancelled.Token));
    }

    [Fact]
    public async Task Waveform_Buckets_CountIsCeilOfDurationOverBucketWidth()
    {
        var path = _wavs.Write([TempWavs.Sine(2, 440, 44_100)], 44_100);

        var buckets = await new WaveformGenerator(_decoder).BucketsAsync(path, 10);

        Assert.InRange(buckets.Length, 199, 201);
        Assert.All(buckets, b => Assert.True(b.Peak >= b.Rms));
    }

    [Fact]
    public async Task Waveform_FullScaleSine_SeparatesPeakFromRms()
    {
        var path = _wavs.Write([TempWavs.Sine(2, 200, 44_100)], 44_100);

        var buckets = await new WaveformGenerator(_decoder).BucketsAsync(path, 10);
        var mid = buckets[buckets.Length / 2];

        Assert.Equal(1.0, mid.Peak, 0.1);
        Assert.Equal(0.707, mid.Rms, 0.1);
    }

    [Fact]
    public async Task Waveform_StreamsProgressively_FromTheShippedFixture()
    {
        var emissions = 0;
        WaveformBucket[] last = [];
        await foreach (var snapshot in new WaveformGenerator(_decoder).BucketStream(Fixtures.ToneStereo60s))
        {
            emissions++;
            last = snapshot;
        }

        Assert.True(emissions > 1);
        Assert.InRange(last.Length, 5_950, 6_050);
        Assert.True(last.Max(b => b.Peak) > 0.05f, "a tone fixture is not silence");
    }

    [Fact]
    public async Task Waveform_ChannelBuckets_OfTheStereoFixture_AreTwoLanes()
    {
        var lanes = await new WaveformGenerator(_decoder).ChannelBucketsAsync(Fixtures.ToneStereo60s, 10, null);

        Assert.Equal(2, lanes.Length);
        Assert.Equal(lanes[0].Length, lanes[1].Length);
    }

    [Fact]
    public async Task Waveform_EndToEnd_ClickColumnMatchesThePlayhead()
    {
        var click = new float[20 * 44_100];
        for (var i = 10 * 44_100; i < (10 * 44_100) + 88; i++)
        {
            click[i] = 1;
        }

        var path = _wavs.Write([click], 44_100);
        var buckets = await new WaveformGenerator(_decoder).BucketsAsync(path, 10);
        var columns = WaveformPeakBucketer.Bucket(buckets.Select(b => b.Peak).ToArray(), 800);
        var argmax = Array.IndexOf(columns, columns.Max());

        Assert.Equal(400, WaveformViewGeometry.ColumnX(argmax, columns.Length, 800), 800.0 / columns.Length);
    }

    [Fact]
    public async Task Ltc_OnOneChannelOfAStereoMix_IsDetectedOnThatChannel()
    {
        var start = Tc(2, 0, 0, 0, SmpteFramerate.Fps25);
        var ltc = new LtcFrameStream(start, 48_000).Samples(10);
        var tone = TempWavs.Sine((double)ltc.Length / 48_000, 440);
        var path = _wavs.Write([tone[..ltc.Length], ltc], 48_000);
        var reader = new LtcAudioReader(new AudioSampleReader(_decoder));

        var result = await reader.DetectTimecodesAsync(path);

        Assert.NotNull(result);
        Assert.Equal(1, result.Channel);
        Assert.InRange(result.Frames[0].Timecode.FrameCount - start.FrameCount, 0, 1);
        Assert.Empty(await reader.DecodeTimecodesAsync(path));
    }

    [Fact]
    public async Task Ltc_OnTheLastChannelOfASixChannelMix_IsDetected()
    {
        var start = Tc(3, 0, 0, 0, SmpteFramerate.Fps25);
        var ltc = new LtcFrameStream(start, 48_000).Samples(10);
        var programme = TempWavs.Sine((double)ltc.Length / 48_000, 440)[..ltc.Length];
        var path = _wavs.Write([programme, programme, programme, programme, programme, ltc], 48_000);

        var result = await new LtcAudioReader(new AudioSampleReader(_decoder)).DetectTimecodesAsync(path);

        Assert.NotNull(result);
        Assert.Equal(5, result.Channel);
    }

    [Fact]
    public async Task Ltc_FullFileAnalysis_BoundsTheStripe()
    {
        var ltc = new LtcFrameStream(Tc(8, 0, 0, 0, SmpteFramerate.Fps30), 48_000).Samples(60);
        var silence = new float[48_000];
        float[] channel = [.. silence, .. ltc, .. silence];
        var path = _wavs.Write([new float[channel.Length], channel], 48_000);

        var result = await new LtcAudioReader(new AudioSampleReader(_decoder)).AnalyzeFullFileAsync(path, 1);
        var track = StripedTimecodeTrackFactory.FromFullFileFrames(result!.Frames, result.Channel, LtcAudioReader.SampleRate);

        Assert.Equal(1.0, track!.ValidFrom!.Value, 0.05);
        Assert.Equal(3.0, track.ValidUntil!.Value, 0.1);
    }

    [Fact]
    public async Task Ltc_TheShippedToneFixture_CarriesNone()
    {
        var result = await new LtcAudioReader(new AudioSampleReader(_decoder)).DetectTimecodesAsync(Fixtures.ToneStereo60s, [10]);
        Assert.Null(result);
    }

    [Fact]
    public async Task Tempo_DetectsAClickTrackWrittenToDisk()
    {
        var samples = new float[14 * 48_000];
        var beat = 60.0 / 125 * 48_000;
        for (var start = 0.0; start < samples.Length; start += beat)
        {
            for (var i = 0; i < 256 && (int)start + i < samples.Length; i++)
            {
                samples[(int)start + i] = 1;
            }
        }

        var path = _wavs.Mono(samples);
        var outcome = await new CueTempoDetect(new AudioSampleReader(_decoder), new SpectralFluxTempoAnalyzer()).DetectAsync(path, null, 4);

        Assert.Equal(CueTempoDetectOutcomeKind.Found, outcome.Kind);
        Assert.Equal(125, outcome.Estimate!.Value.Bpm, 3);
    }

    [Fact]
    public async Task Prewarm_FillsTheCacheFromAFixture()
    {
        var cacheDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mf-prewarm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new WaveformCache(cacheDir);
            var item = new OnlyCue.Core.Document.MediaItem { Id = Guid.NewGuid() };
            var prewarmer = new WaveformPrewarmer(new WaveformGenerator(_decoder), cache, new WaveformBucketCoordinator(), _ => Fixtures.Silent30s);

            await prewarmer.PrewarmAsync([item]);

            var cached = cache.ReadBuckets(WaveformCache.FastFingerprint(Fixtures.Silent30s), WaveformPrewarmer.DefaultBucketMillis);
            Assert.NotNull(cached);
            Assert.InRange(cached.Length, 2_950, 3_050);
            Assert.True(cached.Max(b => b.Peak) < 0.01f, "the silent fixture is silent");
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, true);
            }
        }
    }
}
