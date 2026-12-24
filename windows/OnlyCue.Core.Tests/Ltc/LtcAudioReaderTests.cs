using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Tempo;
using OnlyCue.Core.Tests.Media;

namespace OnlyCue.Core.Tests.Ltc;

/// <summary>Ported from <c>OnlyCueTests/LTCAudioReaderTests.swift</c>. The Swift tests
/// write WAVs and read them through <c>AVAssetReader</c>; here the PCM is served at
/// 48 kHz by <see cref="InMemoryAudioDecoder"/>, and the Windows platform tests repeat
/// the headline cases end-to-end through Media Foundation.</summary>
public sealed class LtcAudioReaderTests
{
    private const int SampleRate = 48_000;
    private readonly InMemoryAudioDecoder _decoder = new();

    private LtcAudioReader Reader => new(new AudioSampleReader(_decoder));

    private static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate = SmpteFramerate.Fps30) => LtcTestTracks.Tc(h, m, s, f, rate);

    private static float[] Ltc(Timecode start, int frames) => new LtcFrameStream(start, SampleRate).Samples(frames);

    private static float[] Tone(int count) =>
        Enumerable.Range(0, count).Select(i => (float)Math.Sin(2 * Math.PI * 440 * i / SampleRate)).ToArray();

    [Fact]
    public async Task DecodeTimecodes_LtcOnOneChannelOfAStereoMix_Decodes()
    {
        var start = Tc(2, 0, 0, 0, SmpteFramerate.Fps25);
        var ltc = Ltc(start, 10);
        var path = _decoder.Add([Tone(ltc.Length), ltc], SampleRate);

        var result = await Reader.DetectTimecodesAsync(path);

        Assert.NotNull(result);
        var first = result.Frames[0].Timecode;
        Assert.Equal(SmpteFramerate.Fps25, first.Rate);
        Assert.InRange(first.FrameCount - start.FrameCount, 0, 1);
        Assert.True(result.Frames.Count >= 8);
        Assert.Equal(1, result.Channel);
    }

    [Fact]
    public async Task DetectTimecodes_NoLtc_ReturnsNull()
    {
        var path = _decoder.Add([new float[SampleRate], new float[SampleRate]], SampleRate);
        Assert.Null(await Reader.DetectTimecodesAsync(path));
    }

    [Fact]
    public async Task DetectTimecodes_LtcOnTheLastChannelOfASixChannelMix_Decodes()
    {
        var start = Tc(3, 0, 0, 0, SmpteFramerate.Fps25);
        var ltc = Ltc(start, 10);
        var programme = Tone(ltc.Length);
        var path = _decoder.Add([programme, programme, programme, programme, programme, ltc], SampleRate);

        var result = await Reader.DetectTimecodesAsync(path);

        Assert.NotNull(result);
        var first = result.Frames[0].Timecode;
        Assert.Equal(SmpteFramerate.Fps25, first.Rate);
        Assert.InRange(first.FrameCount - start.FrameCount, 0, 1);
        Assert.Equal(5, result.Channel);
        Assert.Empty(await Reader.DecodeTimecodesAsync(path));
    }

    [Fact]
    public async Task DetectTimecodes_CancelledTask_Throws()
    {
        var path = _decoder.AddMono(Ltc(Tc(5, 0, 0, 0, SmpteFramerate.Fps25), 10), SampleRate);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Reader.DetectTimecodesAsync(path, cancellationToken: cancelled.Token));
    }

    [Fact]
    public void IsCorroborated_RequiresTwoConsecutiveFrames()
    {
        static LtcDecoder.DecodedFrame Frame(int frameCount) => new(Timecode.FromFrameCount(frameCount, SmpteFramerate.Fps25), 0);

        Assert.False(LtcAudioReader.IsCorroborated([]));
        Assert.False(LtcAudioReader.IsCorroborated([Frame(100)]));
        Assert.False(LtcAudioReader.IsCorroborated([Frame(100), Frame(4000)]));
        Assert.True(LtcAudioReader.IsCorroborated([Frame(100), Frame(101)]));
        Assert.True(LtcAudioReader.IsCorroborated([Frame(100), Frame(4000), Frame(4001)]));
        Assert.True(LtcAudioReader.IsCorroborated([Frame(100), Frame(102)]));
        Assert.False(LtcAudioReader.IsCorroborated([Frame(100), Frame(104)]));
    }

    [Fact]
    public async Task DetectTimecodes_ReturnsNothingWhenNoChannelCorroborates()
    {
        var path = _decoder.AddMono(Ltc(Tc(2, 0, 0, 0, SmpteFramerate.Fps25), 3), SampleRate);

        Assert.Single(await Reader.DecodeTimecodesAsync(path));
        Assert.Null(await Reader.DetectTimecodesAsync(path));
    }

    [Fact]
    public async Task DecodeTimecodes_MonoDownmixOfThatSameMix_FindsNothing()
    {
        var ltc = Ltc(Tc(2, 0, 0, 0, SmpteFramerate.Fps25), 10);
        var path = _decoder.Add([Tone(ltc.Length), ltc], SampleRate);

        Assert.Empty(await Reader.DecodeTimecodesAsync(path));
    }

    [Fact]
    public async Task DetectTimecodes_LtcStartingAfterTheFirstWindow_IsFoundByTheWiderScan()
    {
        var silence = new float[12 * SampleRate];
        var ltc = Ltc(Tc(4, 0, 0, 0, SmpteFramerate.Fps25), 25);
        var path = _decoder.AddMono([.. silence, .. ltc], SampleRate);

        Assert.Null(await Reader.DetectTimecodesAsync(path, [10]));
        var result = await Reader.DetectTimecodesAsync(path);
        Assert.NotNull(result);
        Assert.Equal(SmpteFramerate.Fps25, result.Frames[0].Timecode.Rate);
        Assert.True(result.Frames.Count >= 20);
    }

    [Fact]
    public async Task ReadMonoSamples_RoundTrips()
    {
        var pcm = Ltc(Tc(1, 2, 3, 4), 8);
        var path = _decoder.AddMono(pcm, SampleRate);

        var read = await Reader.ReadMonoSamplesAsync(path);

        Assert.InRange(read.Length, pcm.Length - 64, pcm.Length + 64);
        Assert.Contains(read, v => v != 0);
    }

    [Fact]
    public async Task DecodeTimecodes_RecoversTheStripedRun()
    {
        var start = Tc(10, 20, 30, 5, SmpteFramerate.Fps25);
        const int count = 10;
        var path = _decoder.AddMono(Ltc(start, count), SampleRate);

        var decoded = await Reader.DecodeTimecodesAsync(path);

        Assert.True(decoded.Count >= count - 2);
        var recovered = decoded.Select(d => d.Timecode).ToList();
        var expected = Enumerable.Range(0, count).Select(i => Timecode.FromFrameCount(start.FrameCount + i, start.Rate)).ToList();
        var offset = expected.IndexOf(recovered[0]);
        Assert.InRange(offset, 0, 1);
        Assert.Equal(expected.GetRange(offset, recovered.Count), recovered);
    }

    [Fact]
    public async Task ReadMonoSamples_NonMediaFile_Throws() =>
        await Assert.ThrowsAsync<AudioDecodeException>(() => Reader.ReadMonoSamplesAsync("mem://definitely-not-audio"));

    [Fact]
    public async Task DecodeTimecodes_SilentFile_YieldsNothing()
    {
        var path = _decoder.AddMono(new float[SampleRate], SampleRate);
        Assert.Empty(await Reader.DecodeTimecodesAsync(path));
    }
}

/// <summary>Ported from <c>OnlyCueTests/LTCFullFileAnalysisTests.swift</c>.</summary>
public sealed class LtcFullFileAnalysisTests
{
    private const int SampleRate = 48_000;
    private readonly InMemoryAudioDecoder _decoder = new();

    private LtcAudioReader Reader => new(new AudioSampleReader(_decoder));

    private static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate = SmpteFramerate.Fps30) => LtcTestTracks.Tc(h, m, s, f, rate);

    private static float[] Ltc(Timecode start, int frames, double sampleRate = SampleRate) =>
        new LtcFrameStream(start, sampleRate).Samples(frames);

    private static float[] ToneLike(int count) =>
        Enumerable.Range(0, count).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / SampleRate))).ToArray();

    private static float[] Damaging(float[] samples, params (double From, double To)[] stretches)
    {
        var output = (float[])samples.Clone();
        foreach (var (from, to) in stretches)
        {
            for (var index = (int)(from * SampleRate); index < (int)(to * SampleRate); index++)
            {
                output[index] = 0;
            }
        }

        return output;
    }

    private static double Seconds(LtcDecoder.DecodedFrame? frame)
    {
        Assert.NotNull(frame);
        return (double)frame.Value.StartSample / SampleRate;
    }

    [Fact]
    public async Task AnalyzeFullFile_MeasuresTheExtentOfATrailingSilentTail()
    {
        var ltc = Ltc(Tc(8, 0, 0, 0), 60);
        var silence = new float[SampleRate];
        float[] ltcChannel = [.. silence, .. ltc, .. silence];
        var path = _decoder.Add([ToneLike(ltcChannel.Length), ltcChannel], SampleRate);

        var result = await Reader.AnalyzeFullFileAsync(path, 1);

        Assert.NotNull(result);
        Assert.Equal(1, result.Channel);
        Assert.True(result.Frames.Count >= 55);
        Assert.Equal(1.0, Seconds(result.Frames[0]), 0.05);
        Assert.Equal(3.0, Seconds(result.Frames[^1]), 0.1);
    }

    [Fact]
    public async Task AnalyzeFullFile_OnAChannelWithoutLtc_ReturnsNull()
    {
        var ltc = Ltc(Tc(8, 0, 0, 0), 60);
        var path = _decoder.Add([ToneLike(ltc.Length), ltc], SampleRate);
        Assert.Null(await Reader.AnalyzeFullFileAsync(path, 0));
    }

    [Fact]
    public async Task AnalyzeFullFile_OutOfRangeChannel_ReturnsNull()
    {
        var path = _decoder.AddMono(Ltc(Tc(8, 0, 0, 0), 30), SampleRate);
        Assert.Null(await Reader.AnalyzeFullFileAsync(path, 7));
    }

    [Fact]
    public async Task AnalyzeFullFile_ContinuesPastAStretchItCannotRead()
    {
        var ltc = Ltc(Tc(8, 0, 0, 0), 180);
        var path = _decoder.AddMono(Damaging(ltc, (2.0, 3.5)), SampleRate);

        var result = await Reader.AnalyzeFullFileAsync(path, 0);

        Assert.Equal(6.0, Seconds(result?.Frames[^1]), 0.1);
    }

    [Fact]
    public async Task AnalyzeFullFile_IgnoresTheNextTimecodeAtTheWrongTime()
    {
        var damaged = Damaging(Ltc(Tc(8, 0, 0, 0), 180), (2.0, 3.5));
        var late = Ltc(Tc(8, 0, 1, 27), 6);
        Array.Copy(late, 0, damaged, 120_000, late.Length);
        var path = _decoder.AddMono(damaged, SampleRate);

        var result = await Reader.AnalyzeFullFileAsync(path, 0);

        Assert.Equal(6.0, Seconds(result?.Frames[^1]), 0.1);
    }

    [Fact]
    public async Task AnalyzeFullFile_StopsAtASplice()
    {
        float[] samples = [.. Ltc(Tc(8, 0, 0, 0), 60), .. Ltc(Tc(10, 0, 0, 0), 60)];
        var path = _decoder.AddMono(samples, SampleRate);

        var result = await Reader.AnalyzeFullFileAsync(path, 0);

        Assert.Equal(2.0, Seconds(result?.Frames[^1]), 0.1);
    }

    [Fact]
    public async Task MisreadFirstFrame_IsNotTheAnchor()
    {
        var stray = Ltc(Tc(12, 2, 0, 25), 2);
        var silence = new float[SampleRate / 2];
        var ltc = Ltc(Tc(8, 0, 0, 0), 90);
        var path = _decoder.AddMono([.. stray, .. silence, .. ltc], SampleRate);

        var detected = await Reader.DetectTimecodesAsync(path);
        var measured = await Reader.AnalyzeFullFileAsync(path, 0);

        Assert.Equal(8, detected?.Frames[0].Timecode.Hours);
        Assert.Equal(8, measured?.Frames[0].Timecode.Hours);
        Assert.Equal(((double)stray.Length / SampleRate) + 3.5, Seconds(measured?.Frames[^1]), 0.1);
    }

    [Fact]
    public async Task AnalyzeFullFile_ToleratesSlowDriftAcrossGaps()
    {
        var ltc = Ltc(Tc(8, 0, 0, 0), 2_400, SampleRate * 1.001);
        var path = _decoder.AddMono(Damaging(ltc, (20.0, 21.0), (50.0, 51.0), (70.0, 71.0)), SampleRate);

        var result = await Reader.AnalyzeFullFileAsync(path, 0);

        Assert.Equal(80.0, Seconds(result?.Frames[^1]), 0.2);
    }
}
