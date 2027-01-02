using OnlyCue.Core.Document;
using OnlyCue.Core.Media;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>The platform half of <c>VideoPosterGeneratorTests</c>: a frame grabbed
/// through WinRT <c>MediaComposition</c> from the shipped video fixture.</summary>
public sealed class WindowsVideoPosterGeneratorTests
{
    [Fact]
    public async Task Poster_VideoFixture_ReturnsAPngWithPositiveDimensions()
    {
        var png = await new WindowsVideoPosterGenerator().PosterAsync(Fixtures.SilentVideo90s);

        Assert.True(PngImageInfo.TryReadSize(png, out var width, out var height));
        Assert.True(width > 0);
        Assert.True(height > 0);
        Assert.True(Math.Max(width, height) <= VideoPosterGenerator.DefaultMaxPixelSize);
    }

    [Fact]
    public async Task Poster_HonoursTheMaxPixelSize()
    {
        var png = await new WindowsVideoPosterGenerator().PosterAsync(Fixtures.SilentVideo90s, 64);

        Assert.True(PngImageInfo.TryReadSize(png, out var width, out var height));
        Assert.True(Math.Max(width, height) <= 64);
    }

    [Fact]
    public async Task Poster_AnAudioOnlyFile_ThrowsGenerationFailed() =>
        await Assert.ThrowsAsync<VideoPosterException>(() => new WindowsVideoPosterGenerator().PosterAsync(Fixtures.Silent30s));

    [Fact]
    public async Task Poster_AMissingFile_ThrowsGenerationFailed() =>
        await Assert.ThrowsAsync<VideoPosterException>(() => new WindowsVideoPosterGenerator().PosterAsync(@"C:\definitely\missing.mov"));
}

/// <summary>The import-time probe (path → kind, duration, display name).</summary>
public sealed class WindowsMediaProbeTests
{
    [Fact]
    public async Task AudioFixture_IsAudio_WithItsDuration()
    {
        var result = await new WindowsMediaProbe().ProbeAsync(Fixtures.Silent30s);

        Assert.Equal(MediaKind.Audio, result.Kind);
        Assert.Equal(30, result.DurationSeconds, 0.5);
        Assert.Equal("silent-30s.m4a", result.DisplayName);
    }

    [Fact]
    public async Task VideoFixture_IsVideo_WithItsDuration()
    {
        var result = await new WindowsMediaProbe().ProbeAsync(Fixtures.SilentVideo90s);

        Assert.Equal(MediaKind.Video, result.Kind);
        Assert.Equal(90, result.DurationSeconds, 1.0);
    }

    [Fact]
    public async Task NonMedia_Throws()
    {
        using var wavs = new TempWavs();
        await Assert.ThrowsAsync<AudioDecodeException>(() => new WindowsMediaProbe().ProbeAsync(wavs.Text("not media")));
    }
}

/// <summary>The video engine over <c>Windows.Media.Playback.MediaPlayer</c> (spec W2).
/// Opening and seeking; <see cref="VideoEndTests"/> plays. The fixture has no sound, so
/// neither needs an output device.</summary>
public sealed class MediaPlayerVideoBackendTests
{
    [Fact]
    public void MediaKeys_DoNotReachTheVideo()
    {
        // They would start or pause it without OnlyCue knowing (#989).
        using var backend = new MediaPlayerVideoBackend();

        Assert.False(backend.MediaPlayer.CommandManager.IsEnabled);
    }

    [Fact]
    public async Task Open_TheVideoFixture_ReportsItsDuration_AndExposesThePlayer()
    {
        using var backend = new MediaPlayerVideoBackend();

        var duration = await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);

        Assert.Equal(90, duration, 1.0);
        Assert.NotNull(backend.MediaPlayer.Source);
        Assert.False(backend.IsPlaying);
    }

    [Fact]
    public async Task Seek_MovesThePosition()
    {
        using var backend = new MediaPlayerVideoBackend();
        await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);

        await backend.SeekAsync(10);

        Assert.Equal(10, backend.Position, 0.5);
    }

    [Fact]
    public async Task Open_NonMedia_Throws()
    {
        using var wavs = new TempWavs();
        using var backend = new MediaPlayerVideoBackend();
        await Assert.ThrowsAsync<AudioDecodeException>(() =>
            backend.OpenAsync(new PlayerItem(wavs.Text("nope"), MediaKind.Video, null), CancellationToken.None));
    }

    [Fact]
    public async Task Unload_ClearsTheSource()
    {
        using var backend = new MediaPlayerVideoBackend();
        await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);

        Assert.Equal(0, await backend.OpenAsync(null, CancellationToken.None));
        Assert.Null(backend.MediaPlayer.Source);
    }
}

/// <summary>The end of a video (#975): the same rules as for an audio file, although
/// <c>MediaPlayer</c> starts over when it is told to play there.</summary>
public sealed class VideoEndTests : IAsyncLifetime
{
    private readonly MediaPlayerVideoBackend _backend = new();
    private readonly SemaphoreSlim _ended = new(0);
    private double _duration;

    public async Task InitializeAsync()
    {
        _backend.ReachedEnd += (_, _) => _ended.Release();
        _duration = await Open();
    }

    private Task<double> Open() =>
        _backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);

    public Task DisposeAsync()
    {
        _backend.Dispose();
        _ended.Dispose();
        return Task.CompletedTask;
    }

    private async Task PlayToTheEnd()
    {
        await _backend.SeekAsync(_duration - 0.5);
        _backend.Play();
        Assert.True(await _ended.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>Long enough for <c>MediaPlayer</c> to start over or to report its end.</summary>
    private static Task Settle() => Task.Delay(700);

    [Fact]
    public async Task PlayAtTheEnd_DoesNothing()
    {
        await PlayToTheEnd();

        _backend.Play();
        await Settle();

        Assert.False(_backend.IsPlaying);
        Assert.Equal(_duration, _backend.Position, 0.1);
        Assert.Equal(0, _ended.CurrentCount);
    }

    [Fact]
    public async Task PlayAfterSeekingBack_PlaysFromThere()
    {
        await PlayToTheEnd();

        await _backend.SeekAsync(10);
        _backend.Play();
        await Settle();

        Assert.True(_backend.IsPlaying);
        Assert.InRange(_backend.Position, 10.01, 12);
    }

    [Fact]
    public async Task PlayAfterOpeningAgain_Plays()
    {
        await PlayToTheEnd();

        await Open();
        _backend.Play();
        await Settle();

        Assert.True(_backend.IsPlaying);
        Assert.InRange(_backend.Position, 0.01, 2);
    }

    [Fact]
    public async Task ASeekToTheEndWhilePaused_DoesNotRaiseReachedEnd()
    {
        // Loop and Auto-Next would start playing while the user only drags the playhead.
        await _backend.SeekAsync(_duration);
        await Settle();

        Assert.Equal(0, _ended.CurrentCount);
    }

    [Fact]
    public async Task PlayAfterASeekToTheEnd_EndsOnce_WithoutStartingOver()
    {
        await _backend.SeekAsync(_duration);
        await Settle();

        _backend.Play();
        Assert.True(await _ended.WaitAsync(TimeSpan.FromSeconds(10)));
        _backend.Play();
        await Settle();

        Assert.False(_backend.IsPlaying);
        Assert.Equal(_duration, _backend.Position, 0.1);
        Assert.Equal(0, _ended.CurrentCount);
    }

    [Fact]
    public async Task PlayRightAfterASeekToTheEnd_EndsOnce_WithoutStartingOver()
    {
        // GO on a cue at the very end: MediaPlayer may not have reported its end yet.
        await _backend.SeekAsync(_duration);
        _backend.Play();
        await Settle();

        Assert.False(_backend.IsPlaying);
        Assert.Equal(_duration, _backend.Position, 0.1);
        Assert.Equal(1, _ended.CurrentCount);
    }

    [Fact]
    public async Task AnEndThatIsReportedLate_LeavesPlayWorking()
    {
        // The report comes from another thread: here after the user has dragged back.
        await _backend.SeekAsync(_duration);
        await _backend.SeekAsync(10);
        _backend.OnMediaEnded();

        _backend.Play();
        _backend.OnMediaEnded(); // or later still
        await Settle();

        Assert.True(_backend.IsPlaying);
        Assert.InRange(_backend.Position, 10.01, 12);
        Assert.Equal(0, _ended.CurrentCount);
    }

    [Fact]
    public async Task TheLateEndOfTheLastVideo_LeavesTheNextOnePlaying()
    {
        await Open();
        _backend.OnMediaEnded();

        _backend.Play();
        _backend.OnMediaEnded(); // or later still
        await Settle();

        Assert.True(_backend.IsPlaying);
        Assert.InRange(_backend.Position, 0.01, 2);
        Assert.Equal(0, _ended.CurrentCount);
    }

    [Fact]
    public async Task ALateEndReport_DoesNotUndoAPause()
    {
        // The report comes from another thread, so it can meet any call.
        await _backend.SeekAsync(10);
        for (var round = 0; round < 300; round++)
        {
            _backend.Play();
            using var start = new Barrier(2);
            var report = Task.Run(() =>
            {
                start.SignalAndWait();
                _backend.OnMediaEnded();
            });
            start.SignalAndWait();
            _backend.Pause();
            await report;
        }

        await Settle();
        var at = _backend.Position;
        await Settle();

        Assert.False(_backend.IsPlaying);
        Assert.Equal(at, _backend.Position);
    }

    [Fact]
    public async Task ALateEndReport_MayMeetClosing()
    {
        for (var round = 0; round < 10; round++)
        {
            var backend = new MediaPlayerVideoBackend();
            await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);
            backend.Play();
            using var start = new Barrier(2);
            var report = Task.Run(() =>
            {
                start.SignalAndWait();
                for (var i = 0; i < 200; i++)
                {
                    backend.OnMediaEnded();
                }
            });
            start.SignalAndWait();

            backend.Dispose();

            await report;
        }
    }

    [Fact]
    public async Task ClosingDuringASeek_DoesNotThrow()
    {
        using var backend = new MediaPlayerVideoBackend();
        await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None);
        var seek = backend.SeekAsync(10);

        backend.Dispose();

        await seek;
    }
}

/// <summary>The kind-routing backend the app hands to <see cref="PlayerEngine"/>.</summary>
public sealed class WindowsPlaybackBackendTests
{
    [Fact]
    public async Task RoutesAudioToNAudio_AndVideoToMediaPlayer()
    {
        var sink = new ManualWavePlayer();
        using var backend = new WindowsPlaybackBackend(new NAudioPlaybackBackend(() => sink), new MediaPlayerVideoBackend());

        Assert.Equal(30, await backend.OpenAsync(new PlayerItem(Fixtures.Silent30s, MediaKind.Audio, null), CancellationToken.None), 0.5);
        Assert.Null(backend.MediaPlayer.Source);

        Assert.Equal(90, await backend.OpenAsync(new PlayerItem(Fixtures.SilentVideo90s, MediaKind.Video, null), CancellationToken.None), 1.0);
        Assert.NotNull(backend.MediaPlayer.Source);
    }
}

/// <summary>The platform half of <c>AudioOutputLatencyTests.test_currentSeconds_isWithinSaneBounds</c>.
/// Holds with or without a device (no device reads as 0).</summary>
public sealed class WasapiAudioOutputLatencyTests
{
    [Fact]
    public void CurrentSeconds_IsWithinSaneBounds()
    {
        var latency = WasapiAudioOutputLatency.CurrentSeconds();
        Assert.InRange(latency, 0, AudioOutputLatency.MaximumSeconds);
    }
}
