using NAudio.Wave;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>Video whose sound needs channel access (#913): the picture keeps playing in
/// its own engine, and the audio engine plays the same file next to it. The picture is a
/// fake with a position the test sets; the sound is the real audio engine on a WAV file
/// and an in-memory output.</summary>
public sealed class VideoPlaybackBackendTests : IDisposable
{
    private readonly TempWavs _wavs = new();
    private readonly FakePicture _picture = new();
    private readonly ManualWavePlayer _sink = new();
    private readonly NAudioPlaybackBackend _sound;
    private readonly VideoPlaybackBackend _backend;
    private TaskCompletionSource _tick = new();
    private readonly SemaphoreSlim _waiting = new(0);

    public VideoPlaybackBackendTests()
    {
        // No context: what the app posts to the UI thread runs in place.
        SynchronizationContext.SetSynchronizationContext(null);
        _sound = new NAudioPlaybackBackend(() => _sink);
        _backend = new VideoPlaybackBackend(_picture, _sound, (_, _) =>
        {
            var tick = _tick.Task;
            _waiting.Release();
            return tick;
        });
    }

    public void Dispose()
    {
        _backend.Dispose();
        _waiting.Dispose();
        _wavs.Dispose();
    }

    /// <summary>Music at half scale on the left, LTC-like full scale on the right.</summary>
    private async Task<PlayerItem> Open(int? musicOnly = null)
    {
        var music = Enumerable.Repeat(0.5f, 48_000 * 10).ToArray();
        var ltc = Enumerable.Repeat(-0.9f, 48_000 * 10).ToArray();
        var item = new PlayerItem(_wavs.Write([music, ltc], 48_000), MediaKind.Video, null) { MusicOnlyChannel = musicOnly };
        await _backend.OpenAsync(item, CancellationToken.None);
        return item;
    }

    /// <summary>Lets the next check run, and waits until the one after it is due.</summary>
    private async Task Tick(bool checksGoOn = true)
    {
        await _waiting.WaitAsync(TimeSpan.FromSeconds(5));
        var tick = _tick;
        _tick = new TaskCompletionSource();
        tick.SetResult();
        Assert.Equal(checksGoOn, await _waiting.WaitAsync(checksGoOn ? 5_000 : 100));
    }

    [Fact]
    public async Task WithoutFilters_TheVideoPlaysItsOwnSound()
    {
        await Open();

        _backend.Play();

        Assert.True(_picture.IsPlaying);
        Assert.Equal(1f, _picture.Volume);
        Assert.False(_sound.IsPlaying);
    }

    [Fact]
    public async Task AProgramTap_GetsTheVideosSound()
    {
        var item = await Open();
        _backend.Play();
        var ring = new ProgramAudioRingBuffer(48_000);

        item.ProgramTap = new ProgramAudioTap(ring, 48_000, LtcChannel: 1);
        _sink.Pump(4_800);

        Assert.True(_sound.IsPlaying);
        Assert.Equal(0f, _picture.Volume);
        Assert.Equal(0.5f, ring.Drain(1_000).Max(MathF.Abs), 0.01f);
    }

    [Fact]
    public async Task AMutedPlayer_StillFeedsTheTap()
    {
        var item = await Open();
        var ring = new ProgramAudioRingBuffer(48_000);
        item.ProgramTap = new ProgramAudioTap(ring, 48_000, LtcChannel: null);
        _backend.Volume = 0;

        _backend.Play();
        var output = _sink.Pump(4_800);

        Assert.Equal(0f, output.Max(MathF.Abs));
        Assert.Equal(0f, _picture.Volume);
        Assert.True(ring.Drain(1_000).Max(MathF.Abs) > 0.4f);
    }

    [Fact]
    public async Task TheMusicOnlyFilter_KeepsLtcOutOfAVideo()
    {
        await Open(musicOnly: 1);

        _backend.Play();
        var output = _sink.Pump(4_800);

        Assert.Equal(0f, _picture.Volume);
        Assert.Equal(0.5f, output.Max(MathF.Abs), 0.01f);
    }

    [Fact]
    public async Task RemovingTheFilters_ReturnsToTheVideosOwnSound()
    {
        var item = await Open(musicOnly: 1);
        _backend.Play();

        item.MusicOnlyChannel = null;

        Assert.False(_sound.IsPlaying);
        Assert.Equal(1f, _picture.Volume);
    }

    [Fact]
    public async Task TheSoundStartsWhereThePictureIs()
    {
        var item = await Open();
        _backend.Play();
        _picture.Position = 4;

        item.MusicOnlyChannel = 1;

        Assert.Equal(4, _sound.Position, 0.001);
    }

    [Fact]
    public async Task ASeek_MovesPictureAndSound()
    {
        await Open(musicOnly: 1);
        _backend.Play();

        await _backend.SeekAsync(6);

        Assert.Equal(6, _backend.Position);
        Assert.Equal(6, _sound.Position, 0.001);
    }

    [Fact]
    public async Task SeekingBack_AfterTheSoundRanOut_StartsItAgain()
    {
        // The audio track can be shorter than the picture.
        var item = new PlayerItem(_wavs.Mono(TempWavs.Sine(1, 440)), MediaKind.Video, null) { MusicOnlyChannel = 1 };
        await _backend.OpenAsync(item, CancellationToken.None);
        _backend.Play();
        _sink.Pump(60_000);
        Assert.Equal(PlaybackState.Paused, _sink.PlaybackState);

        await _backend.SeekAsync(0.2);

        Assert.Equal(PlaybackState.Playing, _sink.PlaybackState);
    }

    [Fact]
    public async Task SoundThatIsOff_IsMovedBackToThePicture()
    {
        await Open(musicOnly: 1);
        _backend.Play();
        _picture.Position = 3;

        await Tick();

        Assert.Equal(3, _sound.Position, 0.001);
    }

    [Fact]
    public async Task ASmallOffset_IsLeftAlone()
    {
        // Each correction is an audible jump.
        await Open(musicOnly: 1);
        _backend.Play();
        _picture.Position = 0.02;

        await Tick();

        Assert.Equal(0, _sound.Position, 0.001);
    }

    [Fact]
    public async Task Pause_StopsBoth_AndTheChecks()
    {
        await Open(musicOnly: 1);
        _backend.Play();

        _backend.Pause();
        _picture.Position = 3;
        await Tick(checksGoOn: false);

        Assert.False(_picture.IsPlaying);
        Assert.False(_sound.IsPlaying);
        Assert.Equal(0, _sound.Position, 0.001);
    }

    [Fact]
    public async Task TheEndOfThePicture_EndsBoth_Once()
    {
        var item = await Open(musicOnly: 1);
        var ended = new List<PlayerItem>();
        _backend.ReachedEnd += (_, e) => ended.Add(e);
        _backend.Play();

        _picture.End(item);

        Assert.Equal([item], ended);
        Assert.False(_sound.IsPlaying);
    }

    [Fact]
    public async Task PlayAtTheEnd_LeavesTheSoundOff()
    {
        // The audio track can be longer than the picture.
        var item = await Open(musicOnly: 1);
        _backend.Play();
        _picture.End(item);

        _backend.Play();

        Assert.False(_sound.IsPlaying);
    }

    [Fact]
    public async Task TheSpeed_AppliesToBoth()
    {
        await Open(musicOnly: 1);

        _backend.Rate = 1.25f;

        Assert.Equal(1.25f, _picture.Rate);
        Assert.Equal(1.25f, _sound.Rate);
    }

    [Fact]
    public async Task AVideoWithoutSound_StillPlays()
    {
        var item = new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null) { MusicOnlyChannel = 1 };

        Assert.Equal(60, await _backend.OpenAsync(item, CancellationToken.None));
        _backend.Play();

        Assert.True(_picture.IsPlaying);
        Assert.False(_sound.IsPlaying);
    }

    [Fact]
    public async Task Unloading_IgnoresLaterFilterChanges()
    {
        var item = await Open();
        _backend.Play();
        await _backend.OpenAsync(null, CancellationToken.None);

        item.MusicOnlyChannel = 1;

        Assert.False(_sound.IsPlaying);
    }

    [Fact]
    public async Task AnUpdateThatArrivesAfterDispose_IsIgnored()
    {
        // Closing a document removes the filters and disposes the player in one go.
        var ui = new QueuedContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        var picture = new FakePicture();
        var backend = new VideoPlaybackBackend(picture, new NAudioPlaybackBackend(() => new ManualWavePlayer()));
        SynchronizationContext.SetSynchronizationContext(null);
        var item = new PlayerItem(_wavs.Mono(TempWavs.Sine(1, 440)), MediaKind.Video, null) { MusicOnlyChannel = 0 };
        await backend.OpenAsync(item, CancellationToken.None);

        item.MusicOnlyChannel = null;
        backend.Dispose();
        ui.RunAll();
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<Action> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue(() => d(state));

        public void RunAll()
        {
            while (_queue.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    private sealed class FakePicture : IPlaybackBackend
    {
        private float _volume = 1;
        private bool _disposed;
        private bool _ended;

        public event EventHandler<PlayerItem>? ReachedEnd;

        public bool IsPlaying { get; private set; }

        public float Rate { get; set; } = 1;

        public float Volume
        {
            get => _volume;
            set
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _volume = value;
            }
        }

        public double Position { get; set; }

        public Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
        {
            IsPlaying = false;
            _ended = false;
            Position = 0;
            return Task.FromResult(item is null ? 0.0 : 60);
        }

        public void Play() => IsPlaying = !_ended;

        public void Pause() => IsPlaying = false;

        public Task SeekAsync(double seconds)
        {
            _ended = false;
            Position = seconds;
            return Task.CompletedTask;
        }

        public void End(PlayerItem item)
        {
            IsPlaying = false;
            _ended = true;
            ReachedEnd?.Invoke(this, item);
        }

        public void Dispose() => _disposed = true;
    }
}

/// <summary>The audio engine and its device: the block a device still holds, a device that is
/// unplugged, and one that cannot start.</summary>
public sealed class PlaybackDeviceTests
{
    [Fact]
    public async Task SeekAudible_AllowsForWhatTheDeviceStillHasToPlay()
    {
        using var wavs = new TempWavs();
        var sink = new LaggingWavePlayer { LagFrames = 4_800 }; // 100 ms
        using var backend = new NAudioPlaybackBackend(() => sink);
        await backend.OpenAsync(new PlayerItem(wavs.Mono(TempWavs.Sine(10, 440)), MediaKind.Audio, null), CancellationToken.None);
        backend.Play();
        sink.Pump(24_000);

        backend.SeekAudible(5);
        sink.Pump(4_800); // the old block has now played

        Assert.Equal(5.1, backend.Position, 0.005);
    }

    [Fact]
    public async Task WithoutAnOutputDevice_TheFileIsClosedAgain()
    {
        using var wavs = new TempWavs();
        var path = wavs.Mono(TempWavs.Sine(1, 440));
        using var backend = new NAudioPlaybackBackend(() => throw new InvalidOperationException("no device"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None));

        File.Delete(path); // throws while a reader still has it open
    }

    [Fact]
    public async Task AnUnpluggedDevice_ReportsNothingBuffered()
    {
        using var wavs = new TempWavs();
        var output = new UnpluggedOutput();
        using var backend = new NAudioPlaybackBackend(() => output);
        await backend.OpenAsync(new PlayerItem(wavs.Mono(TempWavs.Sine(5, 440)), MediaKind.Audio, null), CancellationToken.None);
        backend.Play();
        output.Pump(48_000);

        Assert.Equal(1, backend.Position, 0.01);
        backend.SeekAudible(3);
        Assert.Equal(3, backend.Position, 0.01);
    }

    [Fact]
    public async Task ADeviceThatCannotStart_IsDisposed()
    {
        using var wavs = new TempWavs();
        var output = new UnusableOutput();
        using var backend = new NAudioPlaybackBackend(() => output);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            backend.OpenAsync(new PlayerItem(wavs.Mono(TempWavs.Sine(1, 440)), MediaKind.Audio, null), CancellationToken.None));

        Assert.True(output.Disposed);
    }

    private sealed class UnpluggedOutput : ManualWavePlayer, IWavePosition
    {
        public long GetPosition() => throw new System.Runtime.InteropServices.COMException("device invalidated");
    }

    private sealed class UnusableOutput : ManualWavePlayer
    {
        public override void Init(IWaveProvider waveProvider) => throw new InvalidOperationException("in exclusive use");
    }

    /// <summary>An output that reports its position <see cref="LagFrames"/> behind what it took.</summary>
    private sealed class LaggingWavePlayer : ManualWavePlayer, IWavePosition
    {
        private long _frames;

        public int LagFrames { get; init; }

        public override float[] Pump(int frames)
        {
            _frames += frames;
            return base.Pump(frames);
        }

        public long GetPosition() => Math.Max(0, _frames - LagFrames) * OutputWaveFormat.BlockAlign;
    }
}
