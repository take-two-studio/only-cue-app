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
/// Opening needs no output device; playback does, so only open/seek are pinned here.</summary>
public sealed class MediaPlayerVideoBackendTests
{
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
