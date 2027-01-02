using OnlyCue.Core.Presentation;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;

namespace OnlyCue.Core.Media;

/// <summary>Program audio siphoned to the LTC engine's Track channels: the ring it
/// is pushed into, the LTC device's sample rate, and the channel kept out of it
/// (music-only). The data of Swift <c>ProgramAudioTap</c>.</summary>
public sealed record ProgramAudioTap(ProgramAudioRingBuffer Ring, double RenderSampleRate, int? LtcChannel);

/// <summary>
/// One loaded media file — the <c>AVPlayerItem</c> equivalent. Its two mutable
/// fields are the per-item audio filters the Swift side installs as
/// <c>item.audioMix</c> taps; the audio backend reads them on every block, so a
/// filter set before the item reaches the backend holds from its first sample
/// (#864). Thread-safe.
/// </summary>
public sealed class PlayerItem
{
    private volatile int _musicOnlyChannel = -1;
    private volatile ProgramAudioTap? _programTap;

    public PlayerItem(string path, MediaKind kind, Guid? clipId)
    {
        Path = path;
        Kind = kind;
        ClipId = clipId;
    }

    public string Path { get; }

    public MediaKind Kind { get; }

    /// <summary>A filter was set or removed. Fires on the caller's thread.</summary>
    public event EventHandler? AudioFiltersChanged;

    /// <summary>The clip this item was loaded for.</summary>
    public Guid? ClipId { get; }

    /// <summary>The music-only filter (Swift <c>MusicOnlyTap</c>): the LTC channel to
    /// drop and centre the rest over, or <c>null</c>.</summary>
    public int? MusicOnlyChannel
    {
        get => _musicOnlyChannel < 0 ? null : _musicOnlyChannel;
        set
        {
            _musicOnlyChannel = value is { } channel && channel >= 0 ? channel : -1;
            AudioFiltersChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>When set, the backend pushes a stereo copy of the program audio into
    /// the tap's ring (Swift <c>ProgramAudioTap</c>).</summary>
    public ProgramAudioTap? ProgramTap
    {
        get => _programTap;
        set
        {
            _programTap = value;
            AudioFiltersChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>
/// The platform media pipeline under <see cref="PlayerEngine"/>. Windows
/// implementations live in <c>OnlyCue.Platform.Windows.Media</c>: NAudio for audio,
/// <c>Windows.Media.Playback.MediaPlayer</c> for video (spec W2).
/// </summary>
public interface IPlaybackBackend : IDisposable
{
    /// <summary>Raised when an item plays to its natural end (never for a seek to the
    /// end). May fire on a backend thread, or inside <see cref="Play"/>.</summary>
    event EventHandler<PlayerItem>? ReachedEnd;

    bool IsPlaying { get; }

    /// <summary>The applied playback rate (varispeed on Windows).</summary>
    float Rate { get; set; }

    /// <summary>Output volume, 0…1.</summary>
    float Volume { get; set; }

    /// <summary>The current media position, in seconds.</summary>
    double Position { get; }

    /// <summary>Replaces the current item (paused, at 0) and returns its duration in
    /// seconds; <c>null</c> unloads. Throws <see cref="AudioDecodeException"/> when the
    /// file cannot be opened.</summary>
    Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken);

    /// <summary>Plays from the current position. Does nothing once <see cref="ReachedEnd"/> was
    /// raised, until a seek or another item. After a seek to the end it raises
    /// <see cref="ReachedEnd"/> and stays there. Swift keeps this rule in
    /// <c>PlayerEngine.isAtEnd</c>.</summary>
    void Play();

    void Pause();

    Task SeekAsync(double seconds);
}

/// <summary>A playhead move: the previous and the new <see cref="IPlayerEngine.CurrentTime"/>.</summary>
public readonly record struct CurrentTimeChange(double OldValue, double NewValue);

/// <summary>
/// The transport surface the view-model layer drives — the members of Swift
/// <c>PlayerEngine</c>. Implemented by <see cref="PlayerEngine"/>.
/// </summary>
public interface IPlayerEngine
{
    /// <summary>The loaded item reached its natural end.</summary>
    event EventHandler? MediaDidReachEnd;

    /// <summary><see cref="IsPlaying"/> flipped.</summary>
    event EventHandler? PlayingChanged;

    event EventHandler<CurrentTimeChange>? CurrentTimeChanged;

    event EventHandler? LoadedItemChanged;

    double CurrentTime { get; }

    /// <summary>Clock seconds (<see cref="PlayerEngine.Clock"/>) when <see cref="CurrentTime"/>
    /// was last sampled — the anchor a playhead interpolator slides from.</summary>
    double CurrentTimeObservedAt { get; }

    /// <summary>The live rate: 0 while paused.</summary>
    float Rate { get; }

    double Duration { get; }

    bool IsPlaying { get; }

    /// <summary>The user-facing rate <see cref="Play"/> applies, in [0.1, 3.0].</summary>
    float PlaybackRate { get; }

    /// <summary>Output latency (s) sampled at the last <see cref="Play"/>.</summary>
    double OutputLatency { get; }

    PlayerItem? LoadedItem { get; }

    Guid? LoadedClipId { get; }

    Task LoadAsync(string path, MediaKind kind, Guid? clipId = null);

    Task UnloadAsync();

    void Play();

    void Pause();

    void Toggle();

    Task SeekAsync(double seconds);

    void SetAudioMuted(bool muted);

    void SetPlaybackRate(float rate);

    void NudgePlaybackRate(float delta);

    void ResetPlaybackRate();
}

/// <summary>
/// The transport. Mirrors Swift <c>PlayerEngine</c> (<c>OnlyCue/Media/PlayerEngine.swift</c>):
/// load generations so a slow load never lands over a later one, play-while-preparing,
/// the clamped / snapped rate, output-latency sampling at play time, and end-of-media
/// filtered to the loaded item.
/// </summary>
/// <remarks>
/// <para>Use from the UI thread. Construct it there: backend callbacks
/// (<see cref="MediaDidReachEnd"/>) are posted to the <see cref="SynchronizationContext"/>
/// captured at construction, so every event fires on that thread (inline when there is
/// no context, as in tests).</para>
/// <para>Swift's 60 Hz periodic time observer is <see cref="Refresh"/>: call it from the
/// UI's frame / timer tick.</para>
/// </remarks>
public sealed class PlayerEngine : IPlayerEngine, IDisposable
{
    public const float PlaybackRateMin = 0.1f;
    public const float PlaybackRateMax = 3.0f;
    public const float PlaybackRateStep = 0.1f;

    private readonly IPlaybackBackend _backend;
    private readonly Func<double> _outputLatencyProvider;
    private readonly TimeProvider _clock;
    private readonly SynchronizationContext? _context;
    private int _loadGeneration;
    private bool _isPreparing;
    private bool _playsWhenPrepared;
    private bool _wantsToPlay;
    private CancellationTokenSource? _loadCancellation;

    public PlayerEngine(IPlaybackBackend backend, Func<double>? outputLatencyProvider = null, TimeProvider? clock = null)
    {
        _backend = backend;
        _outputLatencyProvider = outputLatencyProvider ?? (() => 0);
        _clock = clock ?? TimeProvider.System;
        _context = SynchronizationContext.Current;
        CurrentTimeObservedAt = Clock();
        _backend.ReachedEnd += OnBackendReachedEnd;
    }

    public event EventHandler? MediaDidReachEnd;

    public event EventHandler? PlayingChanged;

    public event EventHandler<CurrentTimeChange>? CurrentTimeChanged;

    public event EventHandler? LoadedItemChanged;

    public double CurrentTime { get; private set; }

    public double CurrentTimeObservedAt { get; private set; }

    public float Rate { get; private set; }

    public double Duration { get; private set; }

    public bool IsPlaying => Rate > 0;

    public float PlaybackRate { get; private set; } = 1.0f;

    public double OutputLatency { get; private set; }

    /// <summary>Always <c>false</c>: the Windows rate is varispeed — pitch follows the
    /// rate (spec W2), a known difference from AVPlayer's spectral time-stretch.</summary>
    public bool PreservesPitch => false;

    public PlayerItem? LoadedItem { get; private set; }

    public Guid? LoadedClipId { get; private set; }

    /// <summary>Awaited on every new item before it reaches the backend, so a filter
    /// that must hold from the first sample (the LTC music-only filter) is in place.</summary>
    public Func<PlayerItem, Guid?, Task>? PrepareItem { get; set; }

    /// <summary>The engine's clock, in seconds.</summary>
    public double Clock() => (double)_clock.GetTimestamp() / _clock.TimestampFrequency;

    public async Task LoadAsync(string path, MediaKind kind, Guid? clipId = null)
    {
        var item = new PlayerItem(path, kind, clipId);
        var generation = ++_loadGeneration;
        _loadCancellation?.Cancel();
        var cancellation = _loadCancellation = new CancellationTokenSource();
        _isPreparing = true;
        if (PrepareItem is { } prepare)
        {
            await prepare(item, clipId).ConfigureAwait(true);
        }

        if (generation != _loadGeneration)
        {
            return;
        }

        double duration;
        try
        {
            duration = await _backend.OpenAsync(item, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (generation != _loadGeneration)
        {
            return;
        }
        catch
        {
            if (generation == _loadGeneration)
            {
                _isPreparing = false;
                _playsWhenPrepared = false;
                SetLoaded(null, null);
                Duration = 0;
            }

            throw;
        }

        if (generation != _loadGeneration)
        {
            return;
        }

        _isPreparing = false;
        Duration = duration;
        SetRate(0);
        SetCurrentTime(0);
        SetLoaded(item, clipId);
        if (_playsWhenPrepared)
        {
            _playsWhenPrepared = false;
            Play();
        }
    }

    public async Task UnloadAsync()
    {
        _loadGeneration++;
        _loadCancellation?.Cancel();
        _isPreparing = false;
        _playsWhenPrepared = false;
        _wantsToPlay = false;
        _backend.Pause();
        await _backend.OpenAsync(null, CancellationToken.None).ConfigureAwait(true);
        SetLoaded(null, null);
        SetRate(0);
        SetCurrentTime(0);
        Duration = 0;
    }

    public void Play()
    {
        _wantsToPlay = true;
        if (_isPreparing)
        {
            _playsWhenPrepared = true;
            return;
        }

        OutputLatency = AudioOutputLatency.Clamped(_outputLatencyProvider());
        _backend.Rate = PlaybackRate;
        _backend.Play();
        SetRate(_backend.IsPlaying || LoadedItem is null ? PlaybackRate : 0);
        // Re-anchor at the instant rate flips > 0 (#537), so a paused gap is not
        // extrapolated on resume.
        CurrentTimeObservedAt = Clock();
    }

    public void Pause()
    {
        _wantsToPlay = false;
        _playsWhenPrepared = false;
        _backend.Pause();
        SetRate(0);
    }

    public void Toggle()
    {
        if (Rate > 0)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    /// <summary>Mutes the player's own output — the LTC path re-routes program audio
    /// through the LTC device while it runs. Idempotent.</summary>
    public void SetAudioMuted(bool muted) => _backend.Volume = muted ? 0 : 1;

    public async Task SeekAsync(double seconds)
    {
        await _backend.SeekAsync(seconds).ConfigureAwait(true);
        SetCurrentTime(seconds);
        CurrentTimeObservedAt = Clock();
    }

    /// <summary>The periodic observer: samples the backend position and play state.</summary>
    public void Refresh()
    {
        if (LoadedItem is not null)
        {
            SetCurrentTime(_backend.Position);
        }

        CurrentTimeObservedAt = Clock();
        SetRate(_backend.IsPlaying ? _backend.Rate : 0);
    }

    /// <summary>Test seam — sets <see cref="CurrentTime"/> without a backend round trip.</summary>
    public void DebugSetCurrentTime(double seconds)
    {
        SetCurrentTime(seconds);
        CurrentTimeObservedAt = Clock();
    }

    /// <summary>Clamps to [0.1, 3.0] and snaps to 0.1 (float maths, as Swift). Pushed to
    /// the backend live whenever the user has asked to play.</summary>
    public void SetPlaybackRate(float rate)
    {
        var clamped = Math.Clamp(rate, PlaybackRateMin, PlaybackRateMax);
        var snapped = MathF.Round(clamped / PlaybackRateStep, MidpointRounding.AwayFromZero) * PlaybackRateStep;
        PlaybackRate = Math.Clamp(snapped, PlaybackRateMin, PlaybackRateMax);
        if (_wantsToPlay)
        {
            _backend.Rate = PlaybackRate;
            if (Rate > 0)
            {
                Rate = PlaybackRate;
            }
        }
    }

    public void NudgePlaybackRate(float delta) => SetPlaybackRate(PlaybackRate + delta);

    public void ResetPlaybackRate() => SetPlaybackRate(1.0f);

    public void Dispose()
    {
        _backend.ReachedEnd -= OnBackendReachedEnd;
        _loadCancellation?.Cancel();
    }

    private void SetRate(float rate)
    {
        var wasPlaying = IsPlaying;
        Rate = rate;
        if (wasPlaying != IsPlaying)
        {
            PlayingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetCurrentTime(double seconds)
    {
        var old = CurrentTime;
        CurrentTime = seconds;
        if (!old.Equals(seconds))
        {
            CurrentTimeChanged?.Invoke(this, new CurrentTimeChange(old, seconds));
        }
    }

    private void SetLoaded(PlayerItem? item, Guid? clipId)
    {
        LoadedClipId = clipId;
        if (!ReferenceEquals(LoadedItem, item))
        {
            LoadedItem = item;
            LoadedItemChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnBackendReachedEnd(object? sender, PlayerItem item)
    {
        if (_context is { } context && SynchronizationContext.Current != context)
        {
            context.Post(_ => HandleReachedEnd(item), null);
        }
        else
        {
            HandleReachedEnd(item);
        }
    }

    private void HandleReachedEnd(PlayerItem item)
    {
        if (!ReferenceEquals(item, LoadedItem))
        {
            return;
        }

        _wantsToPlay = false;
        SetRate(0);
        MediaDidReachEnd?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Applies a rate shortcut, refusing any non-1.0× target while timecode output is
/// engaged (a varispeed show clock is never what the console expects). Mirrors
/// Swift <c>PlaybackRateController</c> (<c>OnlyCue/UI/PlaybackRateShortcuts.swift</c>);
/// the beep + notification become <see cref="InterlockBlocked"/>.
/// </summary>
public static class EnginePlaybackRate
{
    /// <summary>Raised (sender = the engine) when a change is refused.</summary>
    public static event EventHandler? InterlockBlocked;

    public static void Apply(PlaybackRateChange change, IPlayerEngine engine, bool timecodeOutputEnabled)
    {
        var target = change switch
        {
            PlaybackRateChange.Up => engine.PlaybackRate + 0.1f,
            PlaybackRateChange.Down => engine.PlaybackRate - 0.1f,
            _ => 1.0f,
        };
        if (timecodeOutputEnabled && MathF.Abs(target - 1.0f) > 0.0001f)
        {
            InterlockBlocked?.Invoke(engine, EventArgs.Empty);
            return;
        }

        switch (change)
        {
            case PlaybackRateChange.Up:
                engine.NudgePlaybackRate(0.1f);
                break;
            case PlaybackRateChange.Down:
                engine.NudgePlaybackRate(-0.1f);
                break;
            default:
                engine.ResetPlaybackRate();
                break;
        }
    }
}

/// <summary>
/// Varispeed resampling (spec W2): linear interpolation over a pull source, with a
/// rate that can change between reads. Pitch follows rate. Pure DSP — the NAudio
/// backend wraps it as an <c>ISampleProvider</c>.
/// </summary>
/// <remarks>Read on the audio thread; <see cref="Rate"/> may be set from any thread.</remarks>
public sealed class VarispeedResampler
{
    private readonly Func<float[], int, int, int> _readSource;
    private readonly float[] _prev;
    private readonly float[] _next;
    private float[] _block;
    private int _blockFrames;
    private int _blockCursor;
    private double _fraction;
    private long _prevIndex;
    private bool _primed;
    private bool _ended;
    private volatile float _rate = 1;

    /// <param name="readSource">Fills interleaved samples <c>(buffer, offset, count)</c>,
    /// returning how many were written (0 at the end).</param>
    public VarispeedResampler(int channels, Func<float[], int, int, int> readSource, int blockFrames = 1024)
    {
        Channels = channels;
        _readSource = readSource;
        _prev = new float[channels];
        _next = new float[channels];
        _block = new float[blockFrames * channels];
    }

    public int Channels { get; }

    /// <summary>Source frames per output frame; clamped to (0, 8].</summary>
    public float Rate
    {
        get => _rate;
        set => _rate = Math.Clamp(value, 0.01f, 8f);
    }

    /// <summary>Source position, in frames, of the next output frame.</summary>
    public double SourceFramesConsumed => _prevIndex + _fraction;

    /// <summary>Forgets buffered audio; the next read starts at <paramref name="sourceFrame"/>
    /// (the caller has already repositioned the source there).</summary>
    public void Reset(double sourceFrame = 0)
    {
        _blockFrames = 0;
        _blockCursor = 0;
        _fraction = 0;
        _prevIndex = (long)sourceFrame;
        _primed = false;
        _ended = false;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var frames = count / Channels;
        if (!_primed)
        {
            if (!NextFrame(_prev))
            {
                return 0;
            }

            _ended = !NextFrame(_next);
            if (_ended)
            {
                Array.Copy(_prev, _next, Channels);
            }

            _primed = true;
        }

        var rate = _rate;
        var written = 0;
        while (written < frames)
        {
            while (_fraction >= 1)
            {
                if (_ended)
                {
                    return written * Channels;
                }

                Array.Copy(_next, _prev, Channels);
                _prevIndex++;
                _fraction -= 1;
                if (!NextFrame(_next))
                {
                    _ended = true;
                    Array.Copy(_prev, _next, Channels);
                }
            }

            var t = (float)_fraction;
            var target = offset + (written * Channels);
            for (var channel = 0; channel < Channels; channel++)
            {
                buffer[target + channel] = _prev[channel] + ((_next[channel] - _prev[channel]) * t);
            }

            written++;
            _fraction += rate;
        }

        return written * Channels;
    }

    private bool NextFrame(float[] frame)
    {
        if (_blockCursor >= _blockFrames)
        {
            var read = _readSource(_block, 0, _block.Length);
            _blockFrames = read / Channels;
            _blockCursor = 0;
            if (_blockFrames == 0)
            {
                return false;
            }
        }

        Array.Copy(_block, _blockCursor * Channels, frame, 0, Channels);
        _blockCursor++;
        return true;
    }
}
