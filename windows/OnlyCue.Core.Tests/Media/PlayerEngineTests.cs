using OnlyCue.Core.Document;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>An <see cref="IPlaybackBackend"/> under test control: opens instantly
/// (or when released), never touches audio hardware.</summary>
internal sealed class FakePlaybackBackend : IPlaybackBackend
{
    private TaskCompletionSource? _openGate;

    public Dictionary<string, double> Durations { get; } = [];

    public PlayerItem? Current { get; private set; }

    public List<PlayerItem?> Opened { get; } = [];

    /// <summary>The music-only filter each item carried the moment it reached the backend.</summary>
    public List<int?> ChannelOnArrival { get; } = [];

    public bool IsPlaying { get; private set; }

    public float Rate { get; set; } = 1;

    public float Volume { get; set; } = 1;

    public double Position { get; set; }

    public event EventHandler<PlayerItem>? ReachedEnd;

    /// <summary>Holds every subsequent open until <see cref="ReleaseOpens"/>.</summary>
    public void HoldOpens() => _openGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseOpens() => _openGate?.TrySetResult();

    public async Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
    {
        if (_openGate is { } gate)
        {
            await gate.Task.ConfigureAwait(false);
        }

        if (item is not null && !Durations.ContainsKey(item.Path))
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, "not media");
        }

        Current = item;
        Opened.Add(item);
        ChannelOnArrival.Add(item?.MusicOnlyChannel);
        IsPlaying = false;
        Position = 0;
        return item is null ? 0 : Durations[item.Path];
    }

    public void Play() => IsPlaying = Current is not null;

    public void Pause() => IsPlaying = false;

    public Task SeekAsync(double seconds)
    {
        Position = seconds;
        return Task.CompletedTask;
    }

    public void RaiseEnd(PlayerItem item) => ReachedEnd?.Invoke(this, item);

    public void Dispose()
    {
    }
}

/// <summary>Ported from <c>OnlyCueTests/PlayerEngineTests.swift</c>. The AVPlayer
/// round trips become a fake backend; the NAudio and MediaPlayer backends are
/// tested against the shipped fixtures in <c>OnlyCue.Platform.Windows.Tests</c>.</summary>
public sealed class PlayerEngineTests
{
    private readonly FakePlaybackBackend _backend = new();

    private PlayerEngine MakeEngine(Func<double>? latency = null) => new(_backend, latency ?? (() => 0));

    private string Media(double duration)
    {
        var path = @"C:\media\" + Guid.NewGuid().ToString("N") + ".wav";
        _backend.Durations[path] = duration;
        return path;
    }

    [Fact]
    public async Task Play_SetsRateToOne()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(5), MediaKind.Audio);

        engine.Play();

        Assert.Equal(1.0f, engine.Rate, 0.001f);
        Assert.True(engine.IsPlaying);
        Assert.True(_backend.IsPlaying);
    }

    [Fact]
    public async Task Play_ReAnchorsObservedAt_ForSmoothResume()
    {
        var engine = MakeEngine();
        await Task.Delay(60);
        var resumeInstant = engine.Clock();

        engine.Play();

        Assert.True(engine.CurrentTimeObservedAt >= resumeInstant - 0.005);
    }

    [Fact]
    public async Task Pause_ResetsRateToZero()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(5), MediaKind.Audio);
        engine.Play();

        engine.Pause();

        Assert.Equal(0f, engine.Rate, 0.001f);
        Assert.False(_backend.IsPlaying);
    }

    [Fact]
    public async Task Toggle_FlipsBetweenPlayAndPause()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(5), MediaKind.Audio);

        engine.Toggle();
        Assert.True(engine.IsPlaying);
        engine.Toggle();
        Assert.False(engine.IsPlaying);
    }

    [Fact]
    public async Task Seek_UpdatesCurrentTime()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(5), MediaKind.Audio);

        await engine.SeekAsync(2.5);

        Assert.Equal(2.5, engine.CurrentTime, 0.05);
        Assert.Equal(2.5, _backend.Position, 0.05);
    }

    [Fact]
    public void Play_RefreshesOutputLatencyFromProvider()
    {
        var engine = MakeEngine(() => 0.123);
        Assert.Equal(0, engine.OutputLatency, 1e-9);
        engine.Play();
        Assert.Equal(0.123, engine.OutputLatency, 1e-9);
    }

    [Fact]
    public void Play_ClampsAGarbageLatencyReport()
    {
        var engine = MakeEngine(() => 9);
        engine.Play();
        Assert.Equal(0.5, engine.OutputLatency, 1e-9);
    }

    [Fact]
    public async Task Load_PopulatesDuration()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(3), MediaKind.Audio);
        Assert.Equal(3.0, engine.Duration, 0.1);
    }

    [Fact]
    public async Task Load_RecordsTheLoadedItemAndClip()
    {
        var engine = MakeEngine();
        var clip = Guid.NewGuid();
        var path = Media(3);

        await engine.LoadAsync(path, MediaKind.Audio, clip);

        Assert.Equal(path, engine.LoadedItem?.Path);
        Assert.Equal(clip, engine.LoadedClipId);
        Assert.Same(engine.LoadedItem, _backend.Current);
    }

    [Fact]
    public async Task Load_ANonMediaFile_Throws_AndLeavesNothingLoaded()
    {
        var engine = MakeEngine();
        await Assert.ThrowsAsync<AudioDecodeException>(() => engine.LoadAsync(@"C:\nope.txt", MediaKind.Audio));
        Assert.Null(engine.LoadedItem);
    }

    [Fact]
    public async Task Unload_ClearsEverything()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(3), MediaKind.Audio, Guid.NewGuid());
        engine.Play();

        await engine.UnloadAsync();

        Assert.Null(engine.LoadedItem);
        Assert.Null(engine.LoadedClipId);
        Assert.Equal(0, engine.Duration);
        Assert.Equal(0, engine.CurrentTime);
        Assert.False(engine.IsPlaying);
    }

    [Fact]
    public async Task Refresh_SamplesTheBackendClock()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(10), MediaKind.Audio);
        engine.Play();
        _backend.Position = 4.25;

        engine.Refresh();

        Assert.Equal(4.25, engine.CurrentTime, 1e-9);
        Assert.Equal(1f, engine.Rate);
    }

    [Fact]
    public async Task SetAudioMuted_DrivesTheBackendVolume()
    {
        var engine = MakeEngine();
        await engine.LoadAsync(Media(10), MediaKind.Audio);

        engine.SetAudioMuted(true);
        Assert.Equal(0f, _backend.Volume);
        engine.SetAudioMuted(false);
        Assert.Equal(1f, _backend.Volume);
    }

    /// <summary>From <c>LTCOutputHostTests.test_playWhileAClipIsBeingPrepared_startsThatClip</c>:
    /// play must wait for the clip being prepared instead of starting the outgoing one.</summary>
    [Fact]
    public async Task PlayWhileAClipIsBeingPrepared_StartsThatClip()
    {
        var engine = MakeEngine();
        var path = Media(1);
        await engine.LoadAsync(path, MediaKind.Audio, Guid.NewGuid());
        var gate = new TaskCompletionSource();
        engine.PrepareItem = (_, _) => gate.Task;
        var clip = Guid.NewGuid();

        var load = engine.LoadAsync(path, MediaKind.Audio, clip);
        engine.Play();
        Assert.False(_backend.IsPlaying);
        gate.SetResult();
        await load;

        Assert.Equal(clip, engine.LoadedClipId);
        Assert.True(_backend.IsPlaying);
    }

    /// <summary>From <c>LTCOutputHostTests.test_aClipSwitchedAwayFromWhileLoading_isNotLoaded</c>:
    /// a slow load must not land on top of the clip picked after it.</summary>
    [Fact]
    public async Task ALoadOvertakenByALaterOne_DoesNotLand()
    {
        var engine = MakeEngine();
        var gate = new TaskCompletionSource();
        var calls = 0;
        engine.PrepareItem = (_, _) => ++calls == 1 ? gate.Task : Task.CompletedTask;
        var slowClip = Guid.NewGuid();
        var fastClip = Guid.NewGuid();

        var slow = engine.LoadAsync(Media(1), MediaKind.Audio, slowClip);
        await engine.LoadAsync(Media(2), MediaKind.Audio, fastClip);
        gate.SetResult();
        await slow;

        Assert.Equal(fastClip, engine.LoadedClipId);
        Assert.Equal(2, engine.Duration);
    }

    [Fact]
    public async Task PrepareItem_SeesTheItemBeforeTheBackendDoes()
    {
        var engine = MakeEngine();
        PlayerItem? prepared = null;
        engine.PrepareItem = (item, _) =>
        {
            Assert.Null(_backend.Current);
            item.MusicOnlyChannel = 1;
            prepared = item;
            return Task.CompletedTask;
        };

        await engine.LoadAsync(Media(1), MediaKind.Audio);

        Assert.Same(prepared, _backend.Current);
        Assert.Equal(1, _backend.Current!.MusicOnlyChannel);
    }
}

/// <summary>Ported from <c>OnlyCueTests/PlayerEngineEndOfMediaTests.swift</c>.</summary>
public sealed class PlayerEngineEndOfMediaTests
{
    private readonly FakePlaybackBackend _backend = new();

    private string Media()
    {
        var path = @"C:\media\" + Guid.NewGuid().ToString("N") + ".wav";
        _backend.Durations[path] = 1;
        return path;
    }

    [Fact]
    public async Task PublishesWhenTheItemEndsNaturally()
    {
        var engine = new PlayerEngine(_backend);
        await engine.LoadAsync(Media(), MediaKind.Audio);
        var fired = 0;
        engine.MediaDidReachEnd += (_, _) => fired++;

        _backend.RaiseEnd(engine.LoadedItem!);

        Assert.Equal(1, fired);
    }

    [Fact]
    public async Task DoesNotPublishForADifferentItem()
    {
        var engine = new PlayerEngine(_backend);
        await engine.LoadAsync(Media(), MediaKind.Audio);
        var fired = false;
        engine.MediaDidReachEnd += (_, _) => fired = true;

        _backend.RaiseEnd(new PlayerItem(Media(), MediaKind.Audio, null));

        Assert.False(fired);
    }

    [Fact]
    public async Task ResubscribesAfterReload()
    {
        var engine = new PlayerEngine(_backend);
        await engine.LoadAsync(Media(), MediaKind.Audio);
        var first = engine.LoadedItem!;
        await engine.LoadAsync(Media(), MediaKind.Audio);
        var fired = 0;
        engine.MediaDidReachEnd += (_, _) => fired++;

        _backend.RaiseEnd(first);
        _backend.RaiseEnd(engine.LoadedItem!);

        Assert.Equal(1, fired);
    }

    [Fact]
    public async Task ReachingTheEnd_LeavesTheEnginePaused()
    {
        var engine = new PlayerEngine(_backend);
        await engine.LoadAsync(Media(), MediaKind.Audio);
        engine.Play();

        _backend.RaiseEnd(engine.LoadedItem!);

        Assert.False(engine.IsPlaying);
    }
}

/// <summary>Ported from <c>OnlyCueTests/PlayerEnginePlaybackRateTests.swift</c>.</summary>
public sealed class PlayerEnginePlaybackRateTests
{
    private readonly FakePlaybackBackend _backend = new();

    private PlayerEngine Engine() => new(_backend);

    private string Media()
    {
        var path = @"C:\media\" + Guid.NewGuid().ToString("N") + ".wav";
        _backend.Durations[path] = 1;
        return path;
    }

    [Fact]
    public void DefaultPlaybackRate_IsOnePointZero() => Assert.Equal(1.0f, Engine().PlaybackRate, 0.0001f);

    [Fact]
    public void SetPlaybackRate_ClampsAndSnaps()
    {
        var engine = Engine();
        (float Input, float Expected)[] cases =
        [
            (-1.0f, 0.1f), (0.0f, 0.1f), (0.04f, 0.1f), (0.14f, 0.1f), (0.15f, 0.2f), (2.46f, 2.5f), (3.05f, 3.0f), (99.0f, 3.0f),
        ];
        foreach (var (input, expected) in cases)
        {
            engine.SetPlaybackRate(input);
            Assert.Equal(expected, engine.PlaybackRate, 0.0001f);
        }
    }

    [Fact]
    public void NudgePlaybackRate_Up_StopsAtThree()
    {
        var engine = Engine();
        for (var i = 0; i < 25; i++)
        {
            engine.NudgePlaybackRate(0.1f);
        }

        Assert.Equal(3.0f, engine.PlaybackRate, 0.0001f);
    }

    [Fact]
    public void NudgePlaybackRate_Down_StopsAtOneTenth()
    {
        var engine = Engine();
        for (var i = 0; i < 25; i++)
        {
            engine.NudgePlaybackRate(-0.1f);
        }

        Assert.Equal(0.1f, engine.PlaybackRate, 0.0001f);
    }

    [Fact]
    public void ResetPlaybackRate_ReturnsToOne()
    {
        var engine = Engine();
        engine.SetPlaybackRate(0.5f);
        engine.ResetPlaybackRate();
        Assert.Equal(1.0f, engine.PlaybackRate, 0.0001f);
    }

    [Fact]
    public async Task Play_AppliesCustomPlaybackRate()
    {
        var engine = Engine();
        await engine.LoadAsync(Media(), MediaKind.Audio);
        engine.SetPlaybackRate(0.5f);
        engine.Play();
        Assert.Equal(0.5f, _backend.Rate, 0.01f);
        Assert.Equal(0.5f, engine.Rate, 0.01f);
    }

    [Fact]
    public async Task SetPlaybackRate_WhilePlaying_UpdatesTheBackendRateLive()
    {
        var engine = Engine();
        await engine.LoadAsync(Media(), MediaKind.Audio);
        engine.Play();

        engine.SetPlaybackRate(1.5f);
        Assert.Equal(1.5f, _backend.Rate, 0.01f);
        engine.SetPlaybackRate(0.5f);
        Assert.Equal(0.5f, _backend.Rate, 0.01f);
    }

    [Fact]
    public async Task SetPlaybackRate_WhilePaused_IsAppliedOnTheNextPlay()
    {
        var engine = Engine();
        await engine.LoadAsync(Media(), MediaKind.Audio);

        engine.SetPlaybackRate(2.0f);
        Assert.Equal(1.0f, _backend.Rate);
        engine.Play();
        Assert.Equal(2.0f, _backend.Rate);
    }

    [Fact]
    public void Controller_RateChangeRejectedWhileLtcActive()
    {
        var engine = Engine();
        var blocked = 0;
        PlaybackRateController.InterlockBlocked += OnBlocked;
        try
        {
            PlaybackRateController.Apply(PlaybackRateChange.Reset, engine, timecodeOutputEnabled: true);
            Assert.Equal(1.0f, engine.PlaybackRate, 0.0001f);
            Assert.Equal(0, blocked);

            PlaybackRateController.Apply(PlaybackRateChange.Up, engine, timecodeOutputEnabled: true);
            Assert.Equal(1.0f, engine.PlaybackRate, 0.0001f);
            Assert.Equal(1, blocked);

            PlaybackRateController.Apply(PlaybackRateChange.Down, engine, timecodeOutputEnabled: true);
            Assert.Equal(1.0f, engine.PlaybackRate, 0.0001f);
            Assert.Equal(2, blocked);
        }
        finally
        {
            PlaybackRateController.InterlockBlocked -= OnBlocked;
        }

        void OnBlocked(object? sender, EventArgs e)
        {
            if (ReferenceEquals(sender, engine))
            {
                blocked++;
            }
        }
    }

    [Fact]
    public void Controller_AppliesChangeWhenLtcInactive()
    {
        var engine = Engine();

        PlaybackRateController.Apply(PlaybackRateChange.Up, engine, timecodeOutputEnabled: false);
        Assert.Equal(1.1f, engine.PlaybackRate, 0.0001f);

        PlaybackRateController.Apply(PlaybackRateChange.Down, engine, timecodeOutputEnabled: false);
        PlaybackRateController.Apply(PlaybackRateChange.Down, engine, timecodeOutputEnabled: false);
        Assert.Equal(0.9f, engine.PlaybackRate, 0.0001f);

        PlaybackRateController.Apply(PlaybackRateChange.Reset, engine, timecodeOutputEnabled: false);
        Assert.Equal(1.0f, engine.PlaybackRate, 0.0001f);
    }

    /// <summary>The Windows rate is varispeed (spec W2): the AVFoundation
    /// <c>test_load_setsPitchPreservingTimeStretch</c> contract is inverted on purpose,
    /// and the engine says so for the in-app "known difference" note.</summary>
    [Fact]
    public void Rate_IsVarispeed_PitchFollowsRate() => Assert.False(Engine().PreservesPitch);
}

/// <summary>The resampling DSP behind varispeed playback (spec W2).</summary>
public sealed class VarispeedResamplerTests
{
    private static float[] Pull(VarispeedResampler resampler, int frames)
    {
        var output = new float[frames * resampler.Channels];
        var read = resampler.Read(output, 0, output.Length);
        return output[..read];
    }

    [Fact]
    public void UnitRate_PassesSamplesThrough()
    {
        var source = Enumerable.Range(0, 100).Select(i => (float)i).ToArray();
        var resampler = new VarispeedResampler(1, ArraySource(source));

        var output = Pull(resampler, 50);

        Assert.Equal(source[..50], output);
        Assert.Equal(50, resampler.SourceFramesConsumed);
    }

    [Fact]
    public void DoubleRate_ConsumesTwiceTheSource()
    {
        var source = Enumerable.Range(0, 1000).Select(i => (float)i).ToArray();
        var resampler = new VarispeedResampler(1, ArraySource(source)) { Rate = 2 };

        var output = Pull(resampler, 100);

        Assert.Equal(100, output.Length);
        Assert.Equal(200, resampler.SourceFramesConsumed);
        Assert.Equal(0, output[0], 1e-4f);
        Assert.Equal(198, output[99], 1e-3f);
    }

    [Fact]
    public void HalfRate_InterpolatesBetweenSourceFrames()
    {
        var resampler = new VarispeedResampler(1, ArraySource([0f, 1f, 2f, 3f, 4f])) { Rate = 0.5f };

        var output = Pull(resampler, 4);

        Assert.Equal([0f, 0.5f, 1f, 1.5f], output);
    }

    [Fact]
    public void Stereo_KeepsChannelsApart()
    {
        var resampler = new VarispeedResampler(2, ArraySource([1f, -1f, 2f, -2f, 3f, -3f])) { Rate = 0.5f };

        var output = Pull(resampler, 2);

        Assert.Equal([1f, -1f, 1.5f, -1.5f], output);
    }

    [Fact]
    public void EndOfSource_ReturnsShort_ThenZero()
    {
        var resampler = new VarispeedResampler(1, ArraySource([1f, 2f, 3f]));

        Assert.Equal(3, Pull(resampler, 10).Length);
        Assert.Empty(Pull(resampler, 10));
    }

    [Fact]
    public void Reset_RestartsTheFractionalPosition()
    {
        var source = Enumerable.Range(0, 100).Select(i => (float)i).ToArray();
        var offset = 0;
        var resampler = new VarispeedResampler(1, (buffer, o, c) =>
        {
            var n = Math.Min(c, source.Length - offset);
            Array.Copy(source, offset, buffer, o, n);
            offset += n;
            return n;
        }) { Rate = 0.5f };
        Pull(resampler, 7);

        offset = 50;
        resampler.Reset(sourceFrame: 50);

        Assert.Equal(50, Pull(resampler, 1)[0]);
        Assert.InRange(resampler.SourceFramesConsumed, 50, 51);
    }

    private static Func<float[], int, int, int> ArraySource(float[] source)
    {
        var offset = 0;
        return (buffer, o, count) =>
        {
            var n = Math.Min(count, source.Length - offset);
            Array.Copy(source, offset, buffer, o, n);
            offset += n;
            return n;
        };
    }
}
