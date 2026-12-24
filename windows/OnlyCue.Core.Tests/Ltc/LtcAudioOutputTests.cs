using OnlyCue.Core.Ltc;

namespace OnlyCue.Core.Tests.Ltc;

/// <summary>Ported from <c>OnlyCueTests/LTCAudioOutputTests.swift</c> — the pure buffer
/// helpers (planar here, as the Swift <c>AVAudioPCMBuffer</c> is deinterleaved).</summary>
public sealed class LtcRenderBuffersTests
{
    [Fact]
    public void RenderFormat_SupportsNonStandardChannelCounts()
    {
        Assert.Equal(4, LtcRenderBuffers.RenderFormat(4, 48_000)!.Value.ChannelCount);
        Assert.Equal(1, LtcRenderBuffers.RenderFormat(1, 48_000)!.Value.ChannelCount);
        Assert.Equal(8, LtcRenderBuffers.RenderFormat(8, 48_000)!.Value.ChannelCount);
        Assert.Null(LtcRenderBuffers.RenderFormat(0, 48_000));
        Assert.Null(LtcRenderBuffers.RenderFormat(2, 0));
    }

    [Fact]
    public void MutedSamples_ZerosTheLtcStreamButPreservesLength()
    {
        float[] mono = [0.1f, -0.2f, 0.3f, -0.4f];
        Assert.Equal([0, 0, 0, 0], LtcRenderBuffers.MutedSamples(mono, true));
        Assert.Equal(mono, LtcRenderBuffers.MutedSamples(mono, false));
    }

    [Fact]
    public void MakeBuffer_PlacesSamplesOnTargetChannelAndSilencesOthers()
    {
        float[] mono = [0.1f, -0.2f, 0.3f, -0.4f];
        var buffer = LtcRenderBuffers.MakeBuffer(mono, 4, 2);
        Assert.NotNull(buffer);
        for (var index = 0; index < 4; index++)
        {
            Assert.Equal(index == 2 ? mono : new float[4], buffer[index]);
        }
    }

    [Fact]
    public void MakeBuffer_ClampsOutOfRangeChannel()
    {
        var buffer = LtcRenderBuffers.MakeBuffer([1, 2, 3], 2, 9)!;
        Assert.Equal([1, 2, 3], buffer[1]);
        Assert.Equal([0, 0, 0], buffer[0]);
    }

    [Fact]
    public void MakeBuffer_MonoFormat_PutsSamplesOnTheOnlyChannel() =>
        Assert.Equal([0.5f, -0.5f], LtcRenderBuffers.MakeBuffer([0.5f, -0.5f], 1, 0)![0]);

    [Fact]
    public void MakeBuffer_EmptyInput_IsNull() => Assert.Null(LtcRenderBuffers.MakeBuffer([], 2, 0));

    [Fact]
    public void MakeBufferMulti_PlacesEachSourceOnItsChannel()
    {
        float[] left = [0.1f, 0.2f, 0.3f, 0.4f];
        float[] right = [-0.1f, -0.2f, -0.3f, -0.4f];
        var buffer = LtcRenderBuffers.MakeBuffer([(left, 1), (right, 2)], 4)!;
        Assert.Equal(new float[4], buffer[0]);
        Assert.Equal(left, buffer[1]);
        Assert.Equal(right, buffer[2]);
        Assert.Equal(new float[4], buffer[3]);
    }

    [Fact]
    public void MakeBufferMulti_FansSameSamplesToMultipleChannels()
    {
        float[] ltc = [0.5f, -0.5f, 0.5f, -0.5f];
        var buffer = LtcRenderBuffers.MakeBuffer([(ltc, 0), (ltc, 2)], 4)!;
        Assert.Equal(ltc, buffer[0]);
        Assert.Equal(new float[4], buffer[1]);
        Assert.Equal(ltc, buffer[2]);
        Assert.Equal(new float[4], buffer[3]);
    }

    [Fact]
    public void MakeBufferMulti_ClampsOutOfRangeChannel()
    {
        var buffer = LtcRenderBuffers.MakeBuffer([([1f, 2f], 9)], 2)!;
        Assert.Equal([1, 2], buffer[1]);
        Assert.Equal([0, 0], buffer[0]);
    }

    [Fact]
    public void MakeBufferMulti_MismatchedLengths_IsNull() =>
        Assert.Null(LtcRenderBuffers.MakeBuffer([([1f, 2f, 3f], 0), ([1f, 2f], 1)], 2));

    [Fact]
    public void MakeBufferMulti_EmptyOrZeroLength_IsNull()
    {
        Assert.Null(LtcRenderBuffers.MakeBuffer([], 2));
        Assert.Null(LtcRenderBuffers.MakeBuffer([([], 0)], 2));
    }

    [Fact]
    public void BuffersToSchedule_FillsTheGapToTarget()
    {
        Assert.Equal(5, LtcRenderBuffers.BuffersToSchedule(0, 5));
        Assert.Equal(2, LtcRenderBuffers.BuffersToSchedule(3, 5));
        Assert.Equal(0, LtcRenderBuffers.BuffersToSchedule(5, 5));
    }

    [Fact]
    public void BuffersToSchedule_NeverNegative_EvenIfOverfilledOrNegativeInput()
    {
        Assert.Equal(0, LtcRenderBuffers.BuffersToSchedule(9, 5));
        Assert.Equal(5, LtcRenderBuffers.BuffersToSchedule(-2, 5));
    }

    [Fact]
    public void Interleave_WritesFrameMajor()
    {
        float[] interleaved = new float[6];
        LtcRenderBuffers.Interleave([[1, 2], [3, 4], [5, 6]], interleaved);
        Assert.Equal([1, 3, 5, 2, 4, 6], interleaved);
    }
}

/// <summary>The <see cref="LtcAudioOutput"/> lifecycle — Swift's
/// <c>LTCAudioOutputTests</c> lifecycle cases plus what the Swift side could only
/// verify by ear: the rendered stream decodes, lands on the routed channels, carries
/// program audio, mutes, re-cues on a seek, and rebuilds when the device drops. The
/// device is an in-memory render stream, so no audio hardware is touched.</summary>
public sealed class LtcAudioOutputTests
{
    private static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate = SmpteFramerate.Fps30) => LtcTestTracks.Tc(h, m, s, f, rate);

    private static LtcRoutingSettings Routing(params ChannelRole[] roles) => new(true, null, roles);

    [Fact]
    public void FreshInstance_IsNotRunning()
    {
        var output = new LtcAudioOutput(new FakeRenderFactory());
        Assert.False(output.IsRunning);
        Assert.Null(output.LastError);
        Assert.Null(output.CurrentRenderSampleRate);
    }

    [Fact]
    public void Stop_WhenNotRunning_IsHarmless()
    {
        var output = new LtcAudioOutput(new FakeRenderFactory());
        output.Stop();
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void Update_WhenNotRunning_IsHarmless()
    {
        var output = new LtcAudioOutput(new FakeRenderFactory());
        output.Update(Tc(1, 0, 0, 0));
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void Start_WithNoLtcChannel_RecordsErrorAndStaysStopped()
    {
        var factory = new FakeRenderFactory();
        var output = new LtcAudioOutput(factory);

        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.TrackLeft, ChannelRole.TrackRight));

        Assert.False(output.IsRunning);
        Assert.NotNull(output.LastError);
        Assert.Null(factory.Stream);
    }

    [Fact]
    public void Start_UnavailableDevice_RecordsErrorAndStaysStopped()
    {
        var output = new LtcAudioOutput(new FakeRenderFactory { Unavailable = true });

        output.Start(Tc(0, 0, 0, 0), new LtcRoutingSettings(true, "gone", [ChannelRole.Ltc]));

        Assert.False(output.IsRunning);
        Assert.Equal("The selected audio output device is unavailable.", output.LastError);
    }

    [Fact]
    public void Start_RendersDecodableLtcOnEveryLtcChannel_AndSilenceElsewhere()
    {
        var factory = new FakeRenderFactory { ChannelCount = 4 };
        var output = new LtcAudioOutput(factory);
        var start = Tc(1, 0, 0, 0, SmpteFramerate.Fps25);

        output.Start(start, Routing(ChannelRole.Ltc, ChannelRole.Silent, ChannelRole.Ltc, ChannelRole.Silent));
        var channels = factory.Stream!.Render(48_000);

        Assert.True(output.IsRunning);
        Assert.Equal(48_000, output.CurrentRenderSampleRate);
        var decoded = LtcDecoder.Decode(channels[0], 48_000);
        Assert.True(decoded.Count >= 20);
        Assert.InRange(decoded[0].Timecode.FrameCount - start.FrameCount, 0, 1);
        Assert.Equal(channels[0], channels[2]);
        Assert.All(channels[1], v => Assert.Equal(0, v));
        Assert.All(channels[3], v => Assert.Equal(0, v));
    }

    [Fact]
    public void Start_HonoursTheRoutedAmplitude()
    {
        var factory = new FakeRenderFactory { ChannelCount = 1 };
        var output = new LtcAudioOutput(factory);

        output.Start(Tc(0, 0, 0, 0), new LtcRoutingSettings(true, null, [ChannelRole.Ltc], 0.5f));

        Assert.Equal(0.5f, factory.Stream!.Render(4_800)[0].Max(MathF.Abs), 1e-6f);
    }

    [Fact]
    public void ARenderSplitAcrossManySmallCallbacks_IsSeamless()
    {
        var factory = new FakeRenderFactory { ChannelCount = 1 };
        var output = new LtcAudioOutput(factory);
        var start = Tc(2, 0, 0, 0, SmpteFramerate.Fps30);
        output.Start(start, Routing(ChannelRole.Ltc));

        var pieces = new List<float>();
        for (var i = 0; i < 100; i++)
        {
            pieces.AddRange(factory.Stream!.Render(480)[0]);
        }

        var decoded = LtcDecoder.Decode(pieces, 48_000);
        Assert.True(decoded.Count >= 28);
        for (var i = 1; i < decoded.Count; i++)
        {
            Assert.Equal(decoded[i - 1].Timecode.FrameCount + 1, decoded[i].Timecode.FrameCount);
        }
    }

    [Fact]
    public void ProgramAudio_IsPlayedOntoTheTrackChannels()
    {
        var factory = new FakeRenderFactory { ChannelCount = 3 };
        var output = new LtcAudioOutput(factory);
        var ring = new ProgramAudioRingBuffer(48_000);
        ring.Push([0.25f, -0.5f, 0.25f, -0.5f]);

        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight), ring);
        var channels = factory.Stream!.Render(4);

        Assert.Equal([0.25f, 0.25f, 0, 0], channels[1]);
        Assert.Equal([-0.5f, -0.5f, 0, 0], channels[2]);
    }

    [Fact]
    public void SetLtcMuted_SilencesTheLtcChannel_WithoutStopping()
    {
        var factory = new FakeRenderFactory { ChannelCount = 1 };
        var output = new LtcAudioOutput(factory);
        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc));

        output.SetLtcMuted(true);
        Assert.All(factory.Stream!.Render(4_800)[0], v => Assert.Equal(0, v));
        Assert.True(output.IsRunning);

        output.SetLtcMuted(false);
        Assert.Contains(factory.Stream!.Render(4_800)[0], v => v != 0);
    }

    [Fact]
    public void Update_ReCuesTheStreamOnTheSameDevice()
    {
        var factory = new FakeRenderFactory { ChannelCount = 1 };
        var output = new LtcAudioOutput(factory);
        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc));
        factory.Stream!.Render(4_800);
        var stream = factory.Stream;

        var target = Tc(5, 0, 0, 0);
        output.Update(target);
        var decoded = LtcDecoder.Decode(factory.Stream!.Render(48_000)[0], 48_000);

        Assert.Same(stream, factory.Stream);
        Assert.InRange(decoded[0].Timecode.FrameCount - target.FrameCount, 0, 1);
    }

    [Fact]
    public void Stop_ReleasesTheDevice()
    {
        var factory = new FakeRenderFactory();
        var output = new LtcAudioOutput(factory);
        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc));

        output.Stop();

        Assert.False(output.IsRunning);
        Assert.True(factory.Stream!.Disposed);
        Assert.Null(output.CurrentRenderSampleRate);
    }

    [Fact]
    public void ADeviceDropout_RebuildsFromTheLastTimecode()
    {
        var factory = new FakeRenderFactory();
        var output = new LtcAudioOutput(factory);
        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc));
        var first = factory.Stream!;

        first.RaiseStopped(new IOException("device removed"));

        Assert.NotSame(first, factory.Stream);
        Assert.True(output.IsRunning);
        Assert.Equal(2, factory.OpenCount);
    }

    [Fact]
    public void StateChanged_FiresOnStartAndStop()
    {
        var output = new LtcAudioOutput(new FakeRenderFactory());
        var events = 0;
        output.StateChanged += (_, _) => events++;

        output.Start(Tc(0, 0, 0, 0), Routing(ChannelRole.Ltc));
        output.Stop();

        Assert.True(events >= 2);
    }

    private sealed class FakeRenderFactory : IAudioRenderStreamFactory
    {
        public int ChannelCount { get; init; } = 2;

        public bool Unavailable { get; init; }

        public FakeRenderStream? Stream { get; private set; }

        public int OpenCount { get; private set; }

        public IAudioRenderStream Open(string? deviceUid, AudioRenderCallback render)
        {
            if (Unavailable)
            {
                throw new LtcAudioOutputException(LtcAudioOutputError.DeviceUnavailable);
            }

            OpenCount++;
            Stream = new FakeRenderStream(new AudioRenderFormat(ChannelCount, 48_000), render);
            return Stream;
        }
    }

    private sealed class FakeRenderStream(AudioRenderFormat format, AudioRenderCallback render) : IAudioRenderStream
    {
        public AudioRenderFormat Format { get; } = format;

        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public event EventHandler<Exception?>? Stopped;

        public void Start() => Started = true;

        public void Dispose() => Disposed = true;

        public void RaiseStopped(Exception error) => Stopped?.Invoke(this, error);

        /// <summary>Pulls <paramref name="frames"/> frames and returns them per channel.</summary>
        public float[][] Render(int frames)
        {
            var interleaved = new float[frames * Format.ChannelCount];
            render(interleaved);
            return Enumerable.Range(0, Format.ChannelCount)
                .Select(c => Enumerable.Range(0, frames).Select(f => interleaved[(f * Format.ChannelCount) + c]).ToArray())
                .ToArray();
        }
    }
}
