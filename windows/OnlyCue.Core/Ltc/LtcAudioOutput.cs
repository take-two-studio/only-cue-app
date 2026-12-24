namespace OnlyCue.Core.Ltc;

/// <summary>An audio output device the LTC generator can route to. Mirrors Swift
/// <c>AudioOutputDevice</c> (<c>OnlyCue/LTC/AudioOutputDevice.swift</c>); <see cref="Uid"/>
/// is the stable WASAPI endpoint id, the value persisted in
/// <see cref="LtcRoutingSettings.DeviceUid"/>.</summary>
public sealed record AudioOutputDevice(string Uid, string Name, int OutputChannelCount);

/// <summary>Enumerates output devices. Mirrors Swift <c>AudioOutputDeviceList</c>;
/// implemented on Windows by <c>OnlyCue.Platform.Windows.Ltc.WasapiAudioOutputDeviceCatalog</c>.
/// Returns empty / <c>null</c> rather than throwing when the audio stack is unavailable.</summary>
public interface IAudioOutputDeviceCatalog
{
    /// <summary>Every active render endpoint with at least one channel.</summary>
    IReadOnlyList<AudioOutputDevice> Current();

    AudioOutputDevice? DeviceForUid(string uid);

    AudioOutputDevice? DefaultOutput();
}

/// <summary>The shared-mode format of an opened render stream.</summary>
public readonly record struct AudioRenderFormat(int ChannelCount, double SampleRate);

/// <summary>Fills one block of interleaved float audio (frames × channels). Called
/// on the audio render thread: no blocking, no allocation-heavy work.</summary>
public delegate void AudioRenderCallback(Span<float> interleaved);

/// <summary>An opened, pull-model output stream on one device.</summary>
public interface IAudioRenderStream : IDisposable
{
    AudioRenderFormat Format { get; }

    /// <summary>Raised when the stream stops on its own — the device vanished or
    /// changed format (the Swift <c>AVAudioEngineConfigurationChange</c>). May fire on
    /// any thread.</summary>
    event EventHandler<Exception?>? Stopped;

    void Start();
}

/// <summary>Opens render streams. The Windows implementation is
/// <c>OnlyCue.Platform.Windows.Ltc.WasapiRenderStreamFactory</c> (WASAPI shared mode).</summary>
public interface IAudioRenderStreamFactory
{
    /// <summary>Opens <paramref name="deviceUid"/> (<c>null</c> = the default output).
    /// Throws <see cref="LtcAudioOutputException"/> when the device is missing or its
    /// format unsupported.</summary>
    IAudioRenderStream Open(string? deviceUid, AudioRenderCallback render);
}

public enum LtcAudioOutputError
{
    DeviceUnavailable,
    UnsupportedOutputFormat,
}

/// <summary>Mirrors Swift <c>LTCAudioOutputError</c>, with the same user-facing text.</summary>
public sealed class LtcAudioOutputException : Exception
{
    public LtcAudioOutputException(LtcAudioOutputError error, Exception? inner = null)
        : base(Describe(error), inner)
    {
        Error = error;
    }

    public LtcAudioOutputError Error { get; }

    public static string Describe(LtcAudioOutputError error) => error switch
    {
        LtcAudioOutputError.DeviceUnavailable => "The selected audio output device is unavailable.",
        _ => "The audio output device's format isn't supported.",
    };
}

/// <summary>
/// The transport-facing surface of the LTC generator — what the view-model layer
/// drives. Implemented by <see cref="LtcAudioOutput"/>.
/// </summary>
public interface ILtcAudioOutput
{
    /// <summary>Raised after <see cref="IsRunning"/> / <see cref="LastError"/> change.
    /// May fire off the UI thread (a device dropout rebuilds on the audio thread).</summary>
    event EventHandler? StateChanged;

    bool IsRunning { get; }

    string? LastError { get; }

    /// <summary>The routed device's sample rate while running.</summary>
    double? CurrentRenderSampleRate { get; }

    void Start(Timecode timecode, LtcRoutingSettings routing, ProgramAudioRingBuffer? programRing = null);

    void Stop();

    void Update(Timecode timecode);

    void SetLtcMuted(bool muted);
}

/// <summary>
/// Renders continuous LTC onto the routed device: <see cref="LtcSchedule"/> buffers
/// fanned onto every <see cref="ChannelRole.Ltc"/> channel (#655), program audio
/// from a <see cref="ProgramAudioRingBuffer"/> onto the Track L / R channels, and
/// silence elsewhere. Mirrors Swift <c>LTCAudioOutput</c>
/// (<c>OnlyCue/LTC/LTCAudioOutput.swift</c>), re-shaped for a pull-model device:
/// the render callback draws from the schedule instead of a player node being fed
/// scheduled buffers, so there is no refill timer to starve.
/// </summary>
/// <remarks>Thread-safe. Call <see cref="Start"/> / <see cref="Stop"/> with transport
/// play / pause and <see cref="Update"/> on a seek.</remarks>
public sealed class LtcAudioOutput : ILtcAudioOutput
{
    /// <summary>Target wall-clock length of one LTC buffer.</summary>
    public const double BufferTargetSeconds = 0.1;

    private readonly IAudioRenderStreamFactory _factory;
    private readonly object _lock = new();
    private IAudioRenderStream? _stream;
    private LtcRenderer? _renderer;
    private (Timecode Timecode, LtcRoutingSettings Routing)? _pending;
    private ProgramAudioRingBuffer? _programRing;
    private volatile bool _muted;

    public LtcAudioOutput(IAudioRenderStreamFactory factory)
    {
        _factory = factory;
    }

    public event EventHandler? StateChanged;

    public bool IsRunning { get; private set; }

    public string? LastError { get; private set; }

    public double? CurrentRenderSampleRate { get; private set; }

    public void Start(Timecode timecode, LtcRoutingSettings routing, ProgramAudioRingBuffer? programRing = null)
    {
        if (routing.LtcChannels.Count == 0)
        {
            LastError = "No output channel is assigned to LTC.";
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        lock (_lock)
        {
            _pending = (timecode, routing);
            _programRing = programRing;
            RestartEngine();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_lock)
        {
            TearDownStream();
            _pending = null;
            _programRing = null;
            IsRunning = false;
            CurrentRenderSampleRate = null;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-cues on the open device — a short re-prime, not a reconnect.</summary>
    public void Update(Timecode timecode)
    {
        lock (_lock)
        {
            if (!IsRunning || _pending is not { } pending || _renderer is null)
            {
                return;
            }

            _pending = (timecode, pending.Routing);
            _programRing?.Flush();
            _renderer.Recue(MakeSchedule(timecode, _renderer.SampleRate, pending.Routing));
        }
    }

    /// <summary>Silences the LTC channels on the next block; the encoder keeps running.</summary>
    public void SetLtcMuted(bool muted) => _muted = muted;

    private static LtcSchedule MakeSchedule(Timecode timecode, double sampleRate, LtcRoutingSettings routing) =>
        new(timecode, sampleRate, LtcSchedule.FramesPerBufferForTargetSeconds(BufferTargetSeconds, timecode.Rate), routing.Amplitude);

    private void RestartEngine()
    {
        if (_pending is not { } pending)
        {
            return;
        }

        TearDownStream();
        IsRunning = false;
        LastError = null;
        try
        {
            var stream = _factory.Open(pending.Routing.DeviceUid, Render);
            _stream = stream;
            if (LtcRenderBuffers.RenderFormat(stream.Format.ChannelCount, stream.Format.SampleRate) is not { } format)
            {
                throw new LtcAudioOutputException(LtcAudioOutputError.UnsupportedOutputFormat);
            }

            _renderer = new LtcRenderer(
                MakeSchedule(pending.Timecode, format.SampleRate, pending.Routing),
                format,
                pending.Routing,
                _programRing,
                () => _muted);
            stream.Stopped += OnStreamStopped;
            stream.Start();
            CurrentRenderSampleRate = format.SampleRate;
            IsRunning = true;
        }
        catch (Exception error)
        {
            TearDownStream();
            CurrentRenderSampleRate = null;
            LastError = error.Message;
        }
    }

    private void TearDownStream()
    {
        if (_stream is { } stream)
        {
            stream.Stopped -= OnStreamStopped;
            stream.Dispose();
        }

        _stream = null;
        _renderer = null;
    }

    /// <summary>A device dropout or format change: rebuild from the last timecode.</summary>
    private void OnStreamStopped(object? sender, Exception? error)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(sender, _stream) || !IsRunning)
            {
                return;
            }

            RestartEngine();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Render(Span<float> interleaved)
    {
        var renderer = _renderer;
        if (renderer is null)
        {
            interleaved.Clear();
            return;
        }

        renderer.Render(interleaved);
    }

    /// <summary>The render-thread half: draws LTC samples from the schedule across
    /// callback boundaries and drains program audio from the ring.</summary>
    private sealed class LtcRenderer
    {
        private readonly object _scheduleLock = new();
        private readonly int _channels;
        private readonly int[] _ltc;
        private readonly int[] _left;
        private readonly int[] _right;
        private readonly ProgramAudioRingBuffer? _ring;
        private readonly Func<bool> _isMuted;
        private LtcSchedule _schedule;
        private float[] _current = [];
        private int _cursor;
        private float[] _stereo = [];

        public LtcRenderer(LtcSchedule schedule, AudioRenderFormat format, LtcRoutingSettings routing, ProgramAudioRingBuffer? ring, Func<bool> isMuted)
        {
            _schedule = schedule;
            _channels = format.ChannelCount;
            SampleRate = format.SampleRate;
            _ltc = routing.LtcChannels.Select(Clamp).ToArray();
            _left = routing.TrackLeftChannels.Select(Clamp).ToArray();
            _right = routing.TrackRightChannels.Select(Clamp).ToArray();
            _ring = ring;
            _isMuted = isMuted;
        }

        public double SampleRate { get; }

        public void Recue(LtcSchedule schedule)
        {
            lock (_scheduleLock)
            {
                _schedule = schedule;
                _current = [];
                _cursor = 0;
            }
        }

        public void Render(Span<float> output)
        {
            output.Clear();
            var frames = output.Length / _channels;
            var muted = _isMuted();
            lock (_scheduleLock)
            {
                var written = 0;
                while (written < frames)
                {
                    if (_cursor >= _current.Length)
                    {
                        _current = _schedule.NextBuffer().Samples;
                        _cursor = 0;
                    }

                    var count = Math.Min(frames - written, _current.Length - _cursor);
                    if (!muted)
                    {
                        for (var index = 0; index < count; index++)
                        {
                            var value = _current[_cursor + index];
                            var frame = (written + index) * _channels;
                            foreach (var channel in _ltc)
                            {
                                output[frame + channel] = value;
                            }
                        }
                    }

                    _cursor += count;
                    written += count;
                }
            }

            if (_ring is null || (_left.Length == 0 && _right.Length == 0))
            {
                return;
            }

            if (_stereo.Length < frames * 2)
            {
                _stereo = new float[frames * 2];
            }

            var stereo = _stereo.AsSpan(0, frames * 2);
            _ring.Drain(stereo);
            for (var frame = 0; frame < frames; frame++)
            {
                var baseIndex = frame * _channels;
                foreach (var channel in _left)
                {
                    output[baseIndex + channel] += stereo[frame * 2];
                }

                foreach (var channel in _right)
                {
                    output[baseIndex + channel] += stereo[(frame * 2) + 1];
                }
            }
        }

        private int Clamp(int channel) => Math.Clamp(channel, 0, _channels - 1);
    }
}

/// <summary>Pure buffer helpers. Mirrors Swift <c>LTCAudioOutput+Buffers</c>
/// (<c>OnlyCue/LTC/LTCAudioOutput+Buffers.swift</c>); buffers are planar
/// (one array per channel) like an <c>AVAudioPCMBuffer</c>.</summary>
public static class LtcRenderBuffers
{
    /// <summary>A render format, or <c>null</c> for &lt; 1 channel or a non-positive rate.</summary>
    public static AudioRenderFormat? RenderFormat(int channelCount, double sampleRate) =>
        channelCount >= 1 && sampleRate > 0 ? new AudioRenderFormat(channelCount, sampleRate) : null;

    /// <summary>Each entry on its (clamped) channel, silence elsewhere; <c>null</c> when
    /// empty, zero-length or of mismatched lengths. A later entry on the same channel wins.</summary>
    public static float[][]? MakeBuffer(IReadOnlyList<(float[] Samples, int Channel)> channels, int channelCount)
    {
        if (channels.Count == 0 || channelCount < 1)
        {
            return null;
        }

        var frameCount = channels[0].Samples.Length;
        if (frameCount == 0 || channels.Any(c => c.Samples.Length != frameCount))
        {
            return null;
        }

        var buffer = Enumerable.Range(0, channelCount).Select(_ => new float[frameCount]).ToArray();
        foreach (var (samples, channel) in channels)
        {
            Array.Copy(samples, buffer[Math.Clamp(channel, 0, channelCount - 1)], frameCount);
        }

        return buffer;
    }

    /// <summary>The mono-on-one-channel form.</summary>
    public static float[][]? MakeBuffer(float[] monoSamples, int channelCount, int channel) =>
        MakeBuffer([(monoSamples, channel)], channelCount);

    /// <summary>Zeros of the same length when muted, the samples otherwise.</summary>
    public static float[] MutedSamples(float[] samples, bool isMuted) => isMuted ? new float[samples.Length] : samples;

    /// <summary>How many more buffers reach <paramref name="target"/> from <paramref name="outstanding"/>.</summary>
    public static int BuffersToSchedule(int outstanding, int target) => Math.Max(0, target - Math.Max(0, outstanding));

    /// <summary>Planar → interleaved (frame-major) into <paramref name="destination"/>.</summary>
    public static void Interleave(float[][] planar, Span<float> destination)
    {
        var channels = planar.Length;
        for (var channel = 0; channel < channels; channel++)
        {
            for (var frame = 0; frame < planar[channel].Length; frame++)
            {
                destination[(frame * channels) + channel] = planar[channel][frame];
            }
        }
    }
}
