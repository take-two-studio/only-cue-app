using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>The NAudio audio engine (spec W2) — the platform half of
/// <c>PlayerEngineTests</c>, <c>PlayerEngineEndOfMediaTests</c>,
/// <c>PlayerEnginePlaybackRateTests</c> and the music-only / program-tap paths of
/// <c>MusicOnlyTap</c> / <c>ProgramAudioTap</c>. Output goes to an in-memory
/// <see cref="ManualWavePlayer"/>, so no sound card is needed.</summary>
public sealed class NAudioPlaybackBackendTests : IDisposable
{
    private readonly TempWavs _wavs = new();
    private readonly ManualWavePlayer _sink = new();
    private readonly NAudioPlaybackBackend _backend;

    public NAudioPlaybackBackendTests()
    {
        _backend = new NAudioPlaybackBackend(() => _sink);
    }

    public void Dispose()
    {
        _backend.Dispose();
        _wavs.Dispose();
    }

    private static float Peak(float[] samples) => samples.Length == 0 ? 0 : samples.Max(MathF.Abs);

    [Fact]
    public async Task Open_ReportsTheDuration_OfTheShippedFixture()
    {
        var duration = await _backend.OpenAsync(new PlayerItem(Fixtures.Silent30s, MediaKind.Audio, null), CancellationToken.None);

        Assert.Equal(30, duration, 0.5);
        Assert.False(_backend.IsPlaying);
        Assert.Equal(0, _backend.Position);
    }

    [Fact]
    public async Task Open_NonMedia_Throws() =>
        await Assert.ThrowsAsync<AudioDecodeException>(() =>
            _backend.OpenAsync(new PlayerItem(_wavs.Text("nope"), MediaKind.Audio, null), CancellationToken.None));

    [Fact]
    public async Task Playing_AdvancesThePositionByWhatTheDeviceConsumed()
    {
        var path = _wavs.Mono(TempWavs.Sine(5, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);

        _backend.Play();
        var output = _sink.Pump(48_000);

        Assert.True(_backend.IsPlaying);
        Assert.Equal(48_000 * _sink.OutputWaveFormat.Channels, output.Length);
        Assert.Equal(1.0, _backend.Position, 0.05);
        Assert.True(Peak(output) > 0.5f);
    }

    [Fact]
    public async Task Paused_OutputsSilence_AndHoldsThePosition()
    {
        var path = _wavs.Mono(TempWavs.Sine(5, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);

        var output = _sink.Pump(4_800);

        Assert.Equal(0, Peak(output));
        Assert.Equal(0, _backend.Position);
    }

    [Fact]
    public async Task Seek_MovesThePosition()
    {
        var path = _wavs.Mono(TempWavs.Sine(5, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);

        await _backend.SeekAsync(2.5);
        Assert.Equal(2.5, _backend.Position, 0.01);

        _backend.Play();
        _sink.Pump(24_000);
        Assert.Equal(3.0, _backend.Position, 0.05);
    }

    [Fact]
    public async Task Rate_IsVarispeed_ConsumingSourceFasterOrSlower()
    {
        var path = _wavs.Mono(TempWavs.Sine(10, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);

        _backend.Rate = 2.0f;
        _backend.Play();
        _sink.Pump(48_000);
        Assert.Equal(2.0, _backend.Position, 0.05);

        _backend.Rate = 0.5f;
        _sink.Pump(48_000);
        Assert.Equal(2.5, _backend.Position, 0.05);
    }

    [Fact]
    public async Task ReachingTheEnd_RaisesReachedEnd_ForThatItemOnce()
    {
        var path = _wavs.Mono(TempWavs.Sine(1, 440));
        var item = new PlayerItem(path, MediaKind.Audio, null);
        await _backend.OpenAsync(item, CancellationToken.None);
        var ended = new List<PlayerItem>();
        _backend.ReachedEnd += (_, e) => ended.Add(e);

        _backend.Play();
        _sink.Pump(60_000);
        _sink.Pump(10_000);

        Assert.Equal([item], ended);
        Assert.False(_backend.IsPlaying);
    }

    [Fact]
    public async Task ASeekToTheEnd_DoesNotRaiseReachedEnd()
    {
        var path = _wavs.Mono(TempWavs.Sine(1, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);
        var ended = 0;
        _backend.ReachedEnd += (_, _) => ended++;

        await _backend.SeekAsync(1.0);

        Assert.Equal(0, ended);
    }

    [Fact]
    public async Task MusicOnly_DropsTheLtcChannelFromTheVeryFirstSample()
    {
        var ltc = Enumerable.Range(0, 48_000).Select(i => i % 20 < 10 ? 0.9f : -0.9f).ToArray();
        var path = _wavs.Write([new float[48_000], ltc], 48_000);
        var item = new PlayerItem(path, MediaKind.Audio, null) { MusicOnlyChannel = 1 };
        await _backend.OpenAsync(item, CancellationToken.None);

        _backend.Play();

        Assert.Equal(0, Peak(_sink.Pump(4_800)));
        item.MusicOnlyChannel = null;
        Assert.True(Peak(_sink.Pump(4_800)) > 0.5f, "unfiltered, the LTC square is audible");
    }

    [Fact]
    public async Task Volume_MutesTheOutput()
    {
        var path = _wavs.Mono(TempWavs.Sine(2, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);
        _backend.Play();

        _backend.Volume = 0;

        Assert.Equal(0, Peak(_sink.Pump(4_800)));
    }

    [Fact]
    public async Task ProgramTap_PushesStereoProgramAudioAtTheTapRate()
    {
        var music = TempWavs.Sine(2, 440, 44_100, 0.5);
        var ltc = Enumerable.Range(0, music.Length).Select(i => i % 20 < 10 ? 0.9f : -0.9f).ToArray();
        var path = _wavs.Write([music, ltc], 44_100);
        var ring = new ProgramAudioRingBuffer(96_000);
        var item = new PlayerItem(path, MediaKind.Audio, null) { ProgramTap = new ProgramAudioTap(ring, 48_000, 1) };
        await _backend.OpenAsync(item, CancellationToken.None);

        _backend.Play();
        _sink.Pump(44_100);

        // One second of source at 44.1 kHz arrives as ~48 000 stereo frames at 48 kHz.
        var drained = ring.Drain(48_000);
        Assert.True(Peak(drained) is > 0.4f and < 0.6f, "music only, no LTC square");
        Assert.Contains(drained[90_000..94_000], v => v != 0);
    }

    [Fact]
    public async Task Unload_StopsAndForgetsTheItem()
    {
        var path = _wavs.Mono(TempWavs.Sine(2, 440));
        await _backend.OpenAsync(new PlayerItem(path, MediaKind.Audio, null), CancellationToken.None);
        _backend.Play();

        var duration = await _backend.OpenAsync(null, CancellationToken.None);

        Assert.Equal(0, duration);
        Assert.False(_backend.IsPlaying);
        Assert.Equal(0, _backend.Position);
    }

    [Fact]
    public async Task UnderThePlayerEngine_LoadPlaySeekAndEndOfMediaWork()
    {
        using var engine = new PlayerEngine(_backend);
        var path = _wavs.Mono(TempWavs.Sine(1, 440));
        var ended = 0;
        engine.MediaDidReachEnd += (_, _) => ended++;

        await engine.LoadAsync(path, MediaKind.Audio, Guid.NewGuid());
        Assert.Equal(1.0, engine.Duration, 0.01);

        await engine.SeekAsync(0.5);
        engine.SetPlaybackRate(0.5f);
        engine.Play();
        Assert.Equal(0.5f, _backend.Rate);
        _sink.Pump(48_000);
        engine.Refresh();
        Assert.Equal(1.0, engine.CurrentTime, 0.05);

        // End-of-media comes off the render thread and is posted to the context the
        // engine was built on, so give the posted callback a moment to run.
        _sink.Pump(48_000);
        for (var i = 0; i < 100 && ended == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(1, ended);
        Assert.False(engine.IsPlaying);
    }
}
