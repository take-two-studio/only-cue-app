using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Settings;
using OnlyCue.Core.Tests.Media;

namespace OnlyCue.Core.Tests.Ltc;

internal sealed class FakeHostDocument : IOutputHostDocument
{
    public List<MediaItem> Items { get; } = [];

    public Guid? ActiveItemId { get; set; }

    public SmpteFramerate Framerate { get; set; } = SmpteFramerate.Fps30;

    public MediaItem? ActiveItem => Items.FirstOrDefault(i => i.Id == ActiveItemId);

    public MediaItem? FindItem(Guid id) => Items.FirstOrDefault(i => i.Id == id);
}

internal sealed class FakeLtcOutput : ILtcAudioOutput
{
    public event EventHandler? StateChanged;

    public bool IsRunning { get; private set; }

    public string? LastError => null;

    public double? CurrentRenderSampleRate => IsRunning ? 48_000 : null;

    public List<Timecode> Starts { get; } = [];

    public List<Timecode> Updates { get; } = [];

    public ProgramAudioRingBuffer? LastRing { get; private set; }

    public bool? Muted { get; private set; }

    /// <summary>The device cannot be opened.</summary>
    public bool Fails { get; set; }

    public int Stops { get; private set; }

    public void Start(Timecode timecode, LtcRoutingSettings routing, ProgramAudioRingBuffer? programRing = null)
    {
        Starts.Add(timecode);
        LastRing = programRing;
        IsRunning = !Fails;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        Stops++;
        IsRunning = false;
        LastRing = null;
    }

    /// <summary>The device goes away and cannot be opened again.</summary>
    public void Die()
    {
        IsRunning = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Update(Timecode timecode) => Updates.Add(timecode);

    public void SetLtcMuted(bool muted) => Muted = muted;
}

internal sealed class FakeDefaultAudioOutput : IDefaultAudioOutput
{
    public event EventHandler? Changed;

    public string? Uid { get; private set; } = "speakers";

    public void ChangeTo(string? uid)
    {
        Uid = uid;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Ported from <c>OnlyCueTests/LTCOutputHostTests.swift</c> (which item carries
/// the music-only filter, and when — #864) plus the transport half of
/// <c>LTCOutputHost</c> the Swift suite leaves to manual checks. The filter is the
/// <see cref="PlayerItem.MusicOnlyChannel"/> the NAudio chain applies; no device opens.</summary>
public sealed class LtcOutputHostTests
{
    private readonly FakePlaybackBackend _backend = new();
    private readonly FakeHostDocument _document = new();
    private readonly FakeLtcOutput _output = new();
    private readonly FakeDefaultAudioOutput _default = new();
    private readonly LtcRoutingStore _routing = new(new InMemorySettingsStore());
    private readonly PlayerEngine _engine;

    public LtcOutputHostTests()
    {
        _engine = new PlayerEngine(_backend);
    }

    private MediaItem MakeClip(LtcChannelSelection selection)
    {
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "clip.wav", Kind = MediaKind.Audio, Duration = 1 },
            LtcChannelSelection = selection,
        };
        _backend.Durations[PathOf(item)] = 60;
        _document.Items.Add(item);
        _document.ActiveItemId ??= item.Id;
        return item;
    }

    private static string PathOf(MediaItem item) => @"C:\media\" + item.Id.ToString("N") + ".wav";

    private Task LoadActive() => _engine.LoadAsync(PathOf(_document.ActiveItem!), MediaKind.Audio, _document.ActiveItemId);

    /// <summary>Without a context, what the host posts to the UI thread runs in place.</summary>
    private LtcOutputHost Host()
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return new LtcOutputHost(_engine, _output, _routing, _document, defaultOutput: _default);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public async Task OpeningAClip_FiltersItBeforePlay()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        using var host = Host();

        await LoadActive();

        Assert.Equal(1, _engine.LoadedItem!.MusicOnlyChannel);
    }

    [Fact]
    public async Task SwitchingToAClipOnTheSameChannel_FiltersItBeforePlay()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        var second = MakeClip(LtcChannelSelection.Channel(1));
        using var host = Host();
        await LoadActive();
        var outgoing = _engine.LoadedItem;

        _document.ActiveItemId = second.Id;
        host.OnActiveItemChanged();
        await LoadActive();

        Assert.NotSame(outgoing, _engine.LoadedItem);
        Assert.Equal(1, _engine.LoadedItem!.MusicOnlyChannel);
    }

    [Fact]
    public async Task SwitchingClips_KeepsTheOutgoingFilterUntilTheNextOneLoads()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        var unfiltered = MakeClip(LtcChannelSelection.Denied);
        using var host = Host();
        await LoadActive();

        _document.ActiveItemId = unfiltered.Id;
        host.OnActiveItemChanged();
        Assert.Equal(1, _engine.LoadedItem!.MusicOnlyChannel);

        await LoadActive();
        Assert.Null(_engine.LoadedItem!.MusicOnlyChannel);
    }

    [Fact]
    public async Task ChangingTheChannel_AndUndo_ReachTheLoadedClip()
    {
        var clip = MakeClip(LtcChannelSelection.Auto);
        using var host = Host();
        await LoadActive();
        Assert.Null(_engine.LoadedItem!.MusicOnlyChannel);

        clip.LtcChannelSelection = LtcChannelSelection.Channel(0);
        host.OnExcludedChannelInputsChanged();
        Assert.Equal(0, _engine.LoadedItem.MusicOnlyChannel);

        clip.LtcChannelSelection = LtcChannelSelection.Auto;
        host.OnExcludedChannelInputsChanged();
        Assert.Null(_engine.LoadedItem.MusicOnlyChannel);
    }

    [Fact]
    public async Task AClipIsFilteredBeforeItReachesThePlayer()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        var second = MakeClip(LtcChannelSelection.Channel(1));
        using var host = Host();

        await LoadActive();
        _document.ActiveItemId = second.Id;
        host.OnActiveItemChanged();
        await LoadActive();

        Assert.Equal([1, 1], _backend.ChannelOnArrival);
    }

    [Fact]
    public async Task AnAutoClipFollowsItsResolvedTrack()
    {
        MakeClip(LtcChannelSelection.Auto);
        using var host = Host();
        await LoadActive();

        host.SetStripedTrack(LtcTestTracks.Track(1));

        Assert.Equal(1, _engine.LoadedItem!.MusicOnlyChannel);
    }

    [Fact]
    public async Task PlayingTheOriginalSourceAudio_FiltersNothing()
    {
        var clip = MakeClip(LtcChannelSelection.Channel(1));
        clip.PlaysOriginalSourceAudio = true;
        using var host = Host();

        await LoadActive();

        Assert.Null(_engine.LoadedItem!.MusicOnlyChannel);
    }

    [Fact]
    public async Task Play_WithIncompleteRouting_LeavesLtcOff()
    {
        MakeClip(LtcChannelSelection.Auto);
        using var host = Host();
        await LoadActive();

        _engine.Play();

        Assert.Empty(_output.Starts);
    }

    [Fact]
    public async Task Play_StartsLtcAtThePlayheadTimecode_AndPauseStopsIt()
    {
        var clip = MakeClip(LtcChannelSelection.Auto);
        clip.StartTimecodeFrames = 108_000; // 01:00:00:00 @ 30
        clip.LtcMuted = true;
        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        await _engine.SeekAsync(2);

        _engine.Play();

        Assert.Equal(Timecode.FromFrameCount(108_060, SmpteFramerate.Fps30), _output.Starts.Single());
        Assert.Null(_output.LastRing);
        Assert.True(_output.Muted);

        _engine.Pause();
        Assert.False(_output.IsRunning);
    }

    [Fact]
    public async Task ASeekOverOneSecondWhilePlaying_ReCues()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        _engine.Play();

        _backend.Position = 0.1;
        _engine.Refresh();
        Assert.Empty(_output.Updates);

        await _engine.SeekAsync(30);
        Assert.Equal(Timecode.FromFrameCount(900, SmpteFramerate.Fps30), _output.Updates.Single());
    }

    [Fact]
    public async Task TrackChannels_RouteProgramAudioThroughTheTap_AndMuteThePlayer()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        _routing.Update(new LtcRoutingSettings(true, "interface", [ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight]));
        using var host = Host();
        await LoadActive();

        _engine.Play();

        var item = _engine.LoadedItem!;
        Assert.NotNull(_output.LastRing);
        Assert.Same(_output.LastRing, item.ProgramTap?.Ring);
        Assert.Equal(1, item.ProgramTap?.LtcChannel);
        Assert.Null(item.MusicOnlyChannel);
        Assert.Equal(0f, _backend.Volume);

        _engine.Pause();
        Assert.Null(item.ProgramTap);
        Assert.Equal(1, item.MusicOnlyChannel);
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public async Task LtcOnTheDefaultOutput_MutesThePlayerBeforeItPlays()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, "speakers", [ChannelRole.Ltc, ChannelRole.Silent]));
        using var host = Host();

        await LoadActive();
        Assert.Equal(0f, _backend.Volume); // the first block goes out before the host hears of play

        _engine.Play();
        Assert.True(_output.IsRunning);
        Assert.Equal(0f, _backend.Volume);
    }

    [Fact]
    public async Task LtcOnTheSystemDefaultSetting_MutesThePlayer()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();

        _engine.Play();

        Assert.Equal(0f, _backend.Volume);
    }

    [Fact]
    public async Task LtcOnAnotherDevice_LeavesThePlayerAudible()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, "interface", [ChannelRole.Ltc, ChannelRole.Silent]));
        using var host = Host();
        await LoadActive();

        _engine.Play();

        Assert.True(_output.IsRunning);
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public async Task TurningLtcOff_MakesThePlayerAudibleAgain()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, "speakers", [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        _engine.Play();

        _routing.Update(_routing.Settings.SettingEnabled(false));

        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public async Task WhenTheLtcDeviceFails_ThePlayerStaysAudible()
    {
        MakeClip(LtcChannelSelection.Auto);
        _output.Fails = true;
        _routing.Update(new LtcRoutingSettings(true, "speakers", [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();

        _engine.Play();

        Assert.False(_output.IsRunning);
        Assert.Equal(1f, _backend.Volume);
    }

    [Theory]
    [InlineData(ChannelRole.Silent)]
    [InlineData(ChannelRole.TrackLeft)]
    public async Task LtcDyingDuringPlayback_MakesThePlayerAudible(ChannelRole second)
    {
        MakeClip(LtcChannelSelection.Channel(1));
        _routing.Update(new LtcRoutingSettings(true, "speakers", [ChannelRole.Ltc, second]));
        using var host = Host();
        await LoadActive();
        _engine.Play();
        Assert.Equal(0f, _backend.Volume);

        _output.Die();

        Assert.Equal(1f, _backend.Volume);
        Assert.Null(_engine.LoadedItem!.ProgramTap);
        Assert.Equal(1, _engine.LoadedItem.MusicOnlyChannel); // or the clip's own LTC would be heard
    }

    [Fact]
    public async Task TheLtcDeviceBecomingTheDefault_MutesWithoutRestartingLtc()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, "interface", [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        _engine.Play();

        _default.ChangeTo("interface");

        Assert.Equal(0f, _backend.Volume);
        Assert.Single(_output.Starts);
    }

    [Fact]
    public async Task LeavingTheDefault_KeepsThePlayerMutedUntilTheNextClip()
    {
        // A clip that is open stays on the device it opened on.
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, "speakers", [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        _engine.Play();

        _default.ChangeTo("headphones");
        Assert.Equal(0f, _backend.Volume);

        await LoadActive();
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public async Task ARoutingChangeMidPlayback_Restarts()
    {
        MakeClip(LtcChannelSelection.Auto);
        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc]));
        using var host = Host();
        await LoadActive();
        _engine.Play();

        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc, ChannelRole.Ltc]));

        Assert.Equal(2, _output.Starts.Count);
    }

    [Fact]
    public async Task Dispose_TearsEverythingDown()
    {
        MakeClip(LtcChannelSelection.Channel(1));
        _routing.Update(new LtcRoutingSettings(true, null, [ChannelRole.Ltc, ChannelRole.TrackLeft]));
        var host = Host();
        await LoadActive();
        _engine.Play();

        host.Dispose();

        Assert.False(_output.IsRunning);
        Assert.Null(_engine.PrepareItem);
        Assert.Null(_engine.LoadedItem!.ProgramTap);
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public void TimecodeMapping_IsTheItemStartPlusTheRoundedPlaybackFrames()
    {
        var item = new MediaItem { StartTimecodeFrames = 30 };
        Assert.Equal(Timecode.FromFrameCount(45, SmpteFramerate.Fps30), TimecodeMapping.TimecodeAt(SmpteFramerate.Fps30, 0.5, item));
        Assert.Equal(Timecode.FromFrameCount(30, SmpteFramerate.Fps30), TimecodeMapping.TimecodeAt(SmpteFramerate.Fps30, -4, item));
    }
}
