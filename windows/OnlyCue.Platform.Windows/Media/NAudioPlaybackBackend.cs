using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;

namespace OnlyCue.Platform.Windows.Media;

/// <summary>
/// The audio engine of spec W2: <see cref="MediaFoundationReader"/> → per-item filters
/// (music-only, program tap) → <see cref="VarispeedResampler"/> → stereo → volume →
/// <see cref="WasapiOut"/>. The Windows half of Swift <c>PlayerEngine</c>'s
/// <c>AVPlayer</c>, plus the work <c>MusicOnlyTap</c> / <c>ProgramAudioTap</c> do as
/// <c>MTAudioProcessingTap</c>s.
/// </summary>
/// <remarks>
/// <para>Call from the UI thread. <see cref="ReachedEnd"/> fires on the audio render
/// thread (<see cref="PlayerEngine"/> marshals it).</para>
/// <para>The output is injectable: tests pass an in-memory <see cref="IWavePlayer"/>.</para>
/// </remarks>
public sealed class NAudioPlaybackBackend : IPlaybackBackend
{
    private readonly Func<IWavePlayer> _outputFactory;
    private MediaFoundationReader? _reader;
    private PlaybackChain? _chain;
    private IWavePlayer? _player;
    private float _rate = 1;
    private float _volume = 1;

    /// <param name="outputFactory">Creates the output; defaults to a shared-mode
    /// <see cref="WasapiOut"/> on the default device with 100 ms latency.</param>
    public NAudioPlaybackBackend(Func<IWavePlayer>? outputFactory = null)
    {
        _outputFactory = outputFactory ?? OpenDefaultDevice;
    }

    public event EventHandler<PlayerItem>? ReachedEnd;

    public bool IsPlaying => _chain?.Playing ?? false;

    public float Rate
    {
        get => _rate;
        set
        {
            _rate = value;
            if (_chain is { } chain)
            {
                chain.Rate = value;
            }
        }
    }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            if (_chain is { } chain)
            {
                chain.Volume = value;
            }
        }
    }

    public double Position => _chain?.Position(_player as IWavePosition, _player?.OutputWaveFormat) ?? 0;

    public async Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
    {
        Close();
        if (item is null)
        {
            return 0;
        }

        MediaFoundationReader reader;
        try
        {
            reader = await Task.Run(() => MediaFoundationAudioDecoder.OpenReader(item.Path), cancellationToken).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{item.Path} could not be opened", error);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            reader.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        var chain = new PlaybackChain(reader, item, OnChainEnded) { Rate = _rate, Volume = _volume };
        try
        {
            _player = CreateOutput(chain);
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        _reader = reader;
        _chain = chain;
        return reader.TotalTime.TotalSeconds;
    }

    public void Play()
    {
        if (_chain is not { } chain || chain.Ended)
        {
            return;
        }

        chain.Playing = true;
        _player?.Play();
    }

    public void Pause()
    {
        if (_chain is { } chain)
        {
            chain.Playing = false;
        }

        _player?.Pause();
    }

    public Task SeekAsync(double seconds)
    {
        _chain?.Seek(seconds);
        return Task.CompletedTask;
    }

    /// <summary>Seeks so that <paramref name="seconds"/> is heard now: skips what will have
    /// passed once the device has played the audio it already holds.</summary>
    public void SeekAudible(double seconds) => _chain?.SeekAudible(seconds, _player as IWavePosition, _player?.OutputWaveFormat);

    public void Dispose() => Close();

    private void Close()
    {
        if (_chain is { } chain)
        {
            chain.Playing = false;
        }

        _player?.Stop();
        _player?.Dispose();
        _reader?.Dispose();
        _player = null;
        _reader = null;
        _chain = null;
    }

    /// <summary>The device LTC and <see cref="IDefaultAudioOutput"/> call the default.
    /// <c>WasapiOut</c> would take the console default, which a tool can set apart.</summary>
    private static IWavePlayer OpenDefaultDevice()
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
    }

    private IWavePlayer CreateOutput(PlaybackChain chain)
    {
        var player = _outputFactory();
        try
        {
            player.Init(new SampleToWaveProvider(chain));
            return player;
        }
        catch
        {
            player.Dispose();
            throw;
        }
    }

    private void OnChainEnded(PlaybackChain chain)
    {
        if (!ReferenceEquals(chain, _chain))
        {
            return;
        }

        _player?.Pause();
        ReachedEnd?.Invoke(this, chain.Item);
    }
}

/// <summary>The sample chain for one item. All state is guarded by one lock shared
/// by the render thread and the UI thread.</summary>
internal sealed class PlaybackChain : ISampleProvider
{
    private readonly object _lock = new();
    private readonly MediaFoundationReader _reader;
    private readonly RawSampleProvider _raw;
    private readonly VarispeedResampler _resampler;
    private readonly Action<PlaybackChain> _onEnded;
    private readonly int _channels;
    private readonly double _sampleRate;
    private readonly PushStereoResampler _tapResampler = new();
    private float[] _multi = [];
    private float[] _tapScratch = [];
    private double _base;
    private long _framesDelivered;
    private volatile bool _playing;
    private volatile bool _ended;

    public PlaybackChain(MediaFoundationReader reader, PlayerItem item, Action<PlaybackChain> onEnded)
    {
        _reader = reader;
        Item = item;
        _onEnded = onEnded;
        _raw = new RawSampleProvider(reader);
        _channels = _raw.WaveFormat.Channels;
        _sampleRate = _raw.WaveFormat.SampleRate;
        _resampler = new VarispeedResampler(_channels, ReadFiltered);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat((int)_sampleRate, 2);
    }

    public PlayerItem Item { get; }

    public WaveFormat WaveFormat { get; }

    public bool Playing
    {
        get => _playing && !_ended;
        set => _playing = value;
    }

    public bool Ended => _ended;

    public float Rate
    {
        get => _resampler.Rate;
        set => _resampler.Rate = value;
    }

    public float Volume { get; set; } = 1;

    /// <summary>The audible position: the decode position minus what the device has
    /// been handed but not yet played (when it can say).</summary>
    public double Position(IWavePosition? device, WaveFormat? deviceFormat)
    {
        lock (_lock)
        {
            var decoded = _base + (_resampler.SourceFramesConsumed / _sampleRate);
            return Playing ? Math.Max(_base, decoded - (Buffered(device, deviceFormat) * _resampler.Rate)) : decoded;
        }
    }

    /// <summary>Seconds of output the device holds but has not played; 0 when it cannot say.</summary>
    private double Buffered(IWavePosition? device, WaveFormat? deviceFormat)
    {
        if (device is null || deviceFormat is null || deviceFormat.AverageBytesPerSecond <= 0)
        {
            return 0;
        }

        try
        {
            var played = (double)device.GetPosition() / deviceFormat.AverageBytesPerSecond;
            return Math.Max(0, (_framesDelivered / _sampleRate) - played);
        }
        catch (COMException)
        {
            return 0; // The device was unplugged.
        }
    }

    public void SeekAudible(double seconds, IWavePosition? device, WaveFormat? deviceFormat)
    {
        lock (_lock)
        {
            var target = seconds + (Buffered(device, deviceFormat) * _resampler.Rate);
            Seek(Math.Min(target, _reader.TotalTime.TotalSeconds));
        }
    }

    public void Seek(double seconds)
    {
        lock (_lock)
        {
            _reader.CurrentTime = TimeSpan.FromSeconds(Math.Max(0, seconds));
            _resampler.Reset();
            _base = Math.Max(0, seconds);
            _ended = false;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var frames = count / 2;
        var endedNow = false;
        lock (_lock)
        {
            _framesDelivered += frames;
            if (!Playing)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            if (_multi.Length < frames * _channels)
            {
                _multi = new float[frames * _channels];
            }

            var got = _resampler.Read(_multi, 0, frames * _channels) / _channels;
            var volume = Volume;
            for (var frame = 0; frame < got; frame++)
            {
                var (left, right) = Stereo(_multi, frame * _channels, _channels);
                buffer[offset + (frame * 2)] = left * volume;
                buffer[offset + (frame * 2) + 1] = right * volume;
            }

            if (got < frames)
            {
                Array.Clear(buffer, offset + (got * 2), (frames - got) * 2);
                _ended = true;
                endedNow = true;
            }
        }

        if (endedNow)
        {
            _onEnded(this);
        }

        return count;
    }

    /// <summary>The varispeed source: raw samples with the item's filters applied.</summary>
    private int ReadFiltered(float[] buffer, int offset, int count)
    {
        var read = _raw.Read(buffer, offset, count);
        if (read <= 0)
        {
            return read;
        }

        if (Item.ProgramTap is { } tap)
        {
            if (_tapScratch.Length < read)
            {
                _tapScratch = new float[read];
            }

            Array.Copy(buffer, offset, _tapScratch, 0, read);
            if (tap.LtcChannel is { } tapChannel)
            {
                MusicOnlyMixer.ApplyInPlace(_tapScratch, 0, read, _channels, tapChannel);
            }

            _tapResampler.Push(_tapScratch.AsSpan(0, read), _channels, _sampleRate, tap.RenderSampleRate, tap.Ring);
        }

        if (Item.MusicOnlyChannel is { } channel)
        {
            MusicOnlyMixer.ApplyInPlace(buffer, offset, read, _channels, channel);
        }

        return read;
    }

    /// <summary>Mono duplicates; stereo passes; more channels average even / odd onto L / R.</summary>
    internal static (float Left, float Right) Stereo(float[] samples, int at, int channels)
    {
        if (channels == 1)
        {
            return (samples[at], samples[at]);
        }

        if (channels == 2)
        {
            return (samples[at], samples[at + 1]);
        }

        float left = 0, right = 0;
        int lefts = 0, rights = 0;
        for (var channel = 0; channel < channels; channel++)
        {
            if (channel % 2 == 0)
            {
                left += samples[at + channel];
                lefts++;
            }
            else
            {
                right += samples[at + channel];
                rights++;
            }
        }

        return (left / lefts, right / rights);
    }
}

/// <summary>Streaming linear resampler for the program tap: N-channel in, stereo out
/// at the LTC device's rate, pushed into the ring.</summary>
internal sealed class PushStereoResampler
{
    private float _prevLeft;
    private float _prevRight;
    private bool _hasPrevious;
    private double _phase;
    private float[] _output = [];

    public void Push(ReadOnlySpan<float> interleaved, int channels, double sourceRate, double targetRate, ProgramAudioRingBuffer ring)
    {
        var frames = interleaved.Length / channels;
        var step = sourceRate / targetRate;
        var capacity = ((int)Math.Ceiling(frames / step) + 2) * 2;
        if (_output.Length < capacity)
        {
            _output = new float[capacity];
        }

        var written = 0;
        var samples = interleaved.ToArray();
        for (var frame = 0; frame < frames; frame++)
        {
            var (left, right) = PlaybackChain.Stereo(samples, frame * channels, channels);
            if (!_hasPrevious)
            {
                _prevLeft = left;
                _prevRight = right;
                _hasPrevious = true;
                continue;
            }

            while (_phase < 1)
            {
                var t = (float)_phase;
                _output[written++] = _prevLeft + ((left - _prevLeft) * t);
                _output[written++] = _prevRight + ((right - _prevRight) * t);
                _phase += step;
            }

            _phase -= 1;
            _prevLeft = left;
            _prevRight = right;
        }

        if (written > 0)
        {
            ring.Push(_output.AsSpan(0, written));
        }
    }
}
