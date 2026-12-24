using OnlyCue.Core.Media;
using OnlyCue.Core.Tempo;
using OnlyCue.Core.Tests.Media;

namespace OnlyCue.Core.Tests.Tempo;

/// <summary>Ported from <c>OnlyCueTests/AudioSampleReaderTests.swift</c> (plus the
/// channel-slicing case from <c>LTCAudioReaderTests.swift</c>), over the in-memory
/// decoder; the Windows platform tests repeat the file-backed cases against Media
/// Foundation.</summary>
public sealed class AudioSampleReaderTests
{
    private readonly InMemoryAudioDecoder _decoder = new();

    private AudioSampleReader Reader => new(_decoder);

    private static float[] Ramp(double seconds) => TestSignals.Sine(seconds, 440, 48_000);

    [Fact]
    public async Task ReadMonoSamples_RoundTripsAWrittenFile()
    {
        var path = _decoder.AddMono(Ramp(2.0), 48_000);

        var read = await Reader.ReadMonoSamplesAsync(path);

        Assert.InRange(read.Length, 96_000 - 256, 96_000 + 256);
        Assert.Contains(read, v => MathF.Abs(v) > 0.5f);
    }

    [Fact]
    public async Task ReadMonoSamples_RangeReadsOnlyThatSpan()
    {
        var path = _decoder.AddMono(Ramp(4.0), 48_000);

        var read = await Reader.ReadMonoSamplesAsync(path, new AudioTimeRange(1.0, 2.0));

        Assert.InRange(read.Length, 48_000 - 2_400, 48_000 + 2_400);
        Assert.True(read.Length < 96_000);
    }

    [Fact]
    public async Task ReadMonoSamples_NonMediaFile_Throws()
    {
        await Assert.ThrowsAsync<AudioDecodeException>(() => Reader.ReadMonoSamplesAsync("mem://not-audio"));
    }

    [Fact]
    public async Task ReadMonoSamples_NoAudioTrack_ThrowsNoAudioTrack()
    {
        var path = _decoder.AddNoAudio(5);

        var error = await Assert.ThrowsAsync<AudioDecodeException>(() => Reader.ReadMonoSamplesAsync(path));

        Assert.Equal(AudioDecodeError.NoAudioTrack, error.Error);
    }

    [Fact]
    public async Task ReadMonoSamples_Cancelled_Throws()
    {
        var path = _decoder.AddMono(Ramp(2.0), 48_000);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Reader.ReadMonoSamplesAsync(path, null, cancelled.Token));
    }

    [Fact]
    public async Task ReadInterleaved_KeepsEveryChannel()
    {
        var left = Enumerable.Repeat(0.25f, 4_800).ToArray();
        var right = Enumerable.Repeat(-0.5f, 4_800).ToArray();
        var path = _decoder.Add([left, right], 48_000);

        Assert.Equal(2, await Reader.ChannelCountAsync(path));
        var interleaved = await Reader.ReadInterleavedSamplesAsync(path, 2);

        Assert.Equal(9_600, interleaved.Length);
        Assert.Equal(0.25f, interleaved[100], 1e-6f);
        Assert.Equal(-0.5f, interleaved[101], 1e-6f);
    }

    [Fact]
    public void Channel_SlicesInterleavedSamplesAndPassesMonoThrough()
    {
        float[] interleaved = [1, 10, 100, 2, 20, 200, 3, 30, 300];
        Assert.Equal([1, 2, 3], AudioSampleReader.Channel(0, 3, interleaved));
        Assert.Equal([100, 200, 300], AudioSampleReader.Channel(2, 3, interleaved));
        Assert.Equal([1, 2, 3], AudioSampleReader.Channel(0, 1, [1, 2, 3]));
    }

    [Fact]
    public void Channel_OutsideTheBuffer_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSampleReader.Channel(3, 3, [1, 2, 3]));
}

/// <summary>Ported from <c>OnlyCueTests/SpectralFluxTempoAnalyzerTests.swift</c>.</summary>
public sealed class SpectralFluxTempoAnalyzerTests
{
    private const double SampleRate = 48_000.0;

    private static float[] ClickTrack(double bpm, int beatsPerBar, double durationSeconds, double phaseSeconds = 0)
    {
        var count = (int)(durationSeconds * SampleRate);
        var samples = new float[count];
        var beatSamples = 60.0 / bpm * SampleRate;
        const int burstLen = 256;
        for (var beat = 0; ; beat++)
        {
            var start = (int)Math.Round((phaseSeconds * SampleRate) + (beat * beatSamples), MidpointRounding.AwayFromZero);
            if (start >= count)
            {
                break;
            }

            if (start >= 0)
            {
                var amp = beat % beatsPerBar == 0 ? 1.0f : 0.5f;
                for (var sample = 0; sample < burstLen && start + sample < count; sample++)
                {
                    samples[start + sample] = amp;
                }
            }
        }

        return samples;
    }

    private static float[] DeterministicNoise(double seconds)
    {
        var count = (int)(seconds * SampleRate);
        const ulong multiplier = 6_364_136_223_846_793_005;
        const ulong increment = 1_442_695_040_888_963_407;
        const double scale = 2_147_483_648.0;
        var state = 0x2545_F491_4F6C_DD1DUL;
        var output = new float[count];
        for (var sample = 0; sample < count; sample++)
        {
            state = unchecked((state * multiplier) + increment);
            var unit = (state >> 33) / scale;
            output[sample] = (float)((unit * 2.0) - 1.0);
        }

        return output;
    }

    private static TempoEstimate? Estimate(float[] samples, int beatsPerBar = 4, BpmRange? hint = null) =>
        SpectralFluxTempoAnalyzer.Estimate(samples, SampleRate, beatsPerBar, hint);

    [Fact]
    public void Estimate_RecoversTheTempoOfACleanClickTrack()
    {
        var estimate = Estimate(ClickTrack(125, 4, 16));
        Assert.NotNull(estimate);
        Assert.Equal(125, estimate.Value.Bpm, 2.5);
        Assert.True(estimate.Value.Confidence > 0.5);
    }

    [Fact]
    public void Estimate_RecoversTheDownbeatPhase()
    {
        const double phase = 0.12;
        var estimate = Estimate(ClickTrack(125, 4, 16, phase));
        Assert.NotNull(estimate);
        Assert.Equal(125, estimate.Value.Bpm, 2.5);
        Assert.Equal(phase, estimate.Value.DownbeatOffsetSeconds, 0.12);
    }

    [Fact]
    public void Estimate_ResolvesOctaveErrorTowardThePlausibleRange()
    {
        var estimate = Estimate(ClickTrack(250, 4, 16));
        Assert.NotNull(estimate);
        Assert.Equal(125, estimate.Value.Bpm, 4);
    }

    [Fact]
    public void Estimate_ReturnsNilForSilence() => Assert.Null(Estimate(new float[96_000]));

    [Fact]
    public void Estimate_ReturnsNilForDeterministicNoise() => Assert.Null(Estimate(DeterministicNoise(14)));

    [Fact]
    public void Estimate_ReturnsNilForTooShortInput() => Assert.Null(Estimate(Enumerable.Repeat(0.1f, 1_000).ToArray()));

    [Fact]
    public void Estimate_HandlesATempoChangeWhenHalvesAreAnalyzedSeparately()
    {
        var first = Estimate(ClickTrack(125, 4, 14));
        var second = Estimate(ClickTrack(156.25, 4, 14));
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(125, first.Value.Bpm, 3);
        Assert.Equal(156.25, second.Value.Bpm, 3);
    }

    [Fact]
    public async Task Analyze_Async_DelegatesToEstimate()
    {
        ITempoAnalyzer analyzer = new SpectralFluxTempoAnalyzer();
        var result = await analyzer.AnalyzeAsync(ClickTrack(125, 4, 14), SampleRate, 4, null);
        Assert.NotNull(result);
        Assert.Equal(125, result.Value.Bpm, 3);
    }
}

/// <summary>Pins <c>CueTempoDetect</c> (<c>OnlyCue/UI/CueTempoDetect.swift</c>): read the
/// span, analyse, and map every failure to its outcome.</summary>
public sealed class CueTempoDetectTests
{
    private readonly InMemoryAudioDecoder _decoder = new();

    private static float[] Clicks(double bpm, double seconds)
    {
        var samples = new float[(int)(seconds * 48_000)];
        var beat = 60.0 / bpm * 48_000;
        for (var start = 0.0; start < samples.Length; start += beat)
        {
            for (var i = 0; i < 256 && (int)start + i < samples.Length; i++)
            {
                samples[(int)start + i] = 1;
            }
        }

        return samples;
    }

    private CueTempoDetect Detector => new(new AudioSampleReader(_decoder), new SpectralFluxTempoAnalyzer());

    [Fact]
    public async Task Detect_FindsTheTempo()
    {
        var path = _decoder.AddMono(Clicks(125, 14), 48_000);

        var outcome = await Detector.DetectAsync(path, null, 4);

        Assert.Equal(CueTempoDetectOutcomeKind.Found, outcome.Kind);
        Assert.Equal(125, outcome.Estimate!.Value.Bpm, 3);
    }

    [Fact]
    public async Task Detect_Silence_IsNotDetected()
    {
        var path = _decoder.AddMono(new float[96_000], 48_000);
        Assert.Equal(CueTempoDetectOutcomeKind.NotDetected, (await Detector.DetectAsync(path, null, 4)).Kind);
    }

    [Fact]
    public async Task Detect_NoAudioTrack_IsNoAudio()
    {
        var path = _decoder.AddNoAudio(10);
        Assert.Equal(CueTempoDetectOutcomeKind.NoAudio, (await Detector.DetectAsync(path, null, 4)).Kind);
    }

    [Fact]
    public async Task Detect_UnresolvedOrUnreadable_Fails()
    {
        Assert.Equal(CueTempoDetectOutcomeKind.Failed, (await Detector.DetectAsync(null, null, 4)).Kind);
        Assert.Equal(CueTempoDetectOutcomeKind.Failed, (await Detector.DetectAsync("mem://missing", null, 4)).Kind);
    }
}
