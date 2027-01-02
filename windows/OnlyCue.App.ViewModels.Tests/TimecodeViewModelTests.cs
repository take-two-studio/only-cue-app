using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// LTC striped on imported audio (v0.19–v0.32): detection on load, remembering
/// the track in the document (#754), music-only waveform (#v0.20/0.22), the
/// FILE readout with its valid extent (#793), channel selection, Re-detect /
/// Clear, the preview badge and the media-row tag.
/// </summary>
public sealed class TimecodeViewModelTests
{
    private readonly FakePlaybackEngine _engine = new();
    private readonly FakeWaveformProvider _waveforms = new();
    private readonly FakeStripedTimecodeResolver _resolver = new();

    private static StripedTimecodeTrack Track(int channel = 1, double? validFrom = 2, double? validUntil = 50) => new()
    {
        AnchorTimecode = Timecode.FromFrameCount(30 * 3600, SmpteFramerate.Fps30), // 01:00:00:00
        AnchorPlaybackSeconds = 0,
        LtcChannel = channel,
        ValidFrom = validFrom,
        ValidUntil = validUntil
    };

    private DocumentViewModel MakeVm(Action<MediaItem>? configure = null)
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "striped.wav", Duration = 60 } };
        configure?.Invoke(item);
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), _waveforms, new InMemorySettingsStore(),
            _resolver, new StripedTimecodeCache()));
    }

    [Fact]
    public async Task Load_DetectsAndRemembersTheTrack()
    {
        _resolver.Track = Track();
        using var vm = MakeVm();

        await vm.ReloadActiveAsync();

        Assert.NotNull(vm.Timecode.Track);
        Assert.Equal(1, vm.Model.ActiveItem!.RememberedLtc!.LtcChannel);
        Assert.True(vm.Timecode.HasFileTimecode);
        Assert.False(vm.IsDirty); // remembering is not an edit
    }

    [Fact]
    public async Task MusicOnly_ExcludesTheLtcChannelFromTheWaveform()
    {
        _resolver.Track = Track(channel: 1);
        using var vm = MakeVm();

        await vm.ReloadActiveAsync();

        Assert.Equal(1, vm.Timecode.ExcludedChannel);
        Assert.Equal(1, _waveforms.LastExcludedChannel);
    }

    [Fact]
    public async Task PlayingOriginalAudio_KeepsTheLtcChannel()
    {
        _resolver.Track = Track(channel: 1);
        using var vm = MakeVm(item => item.PlaysOriginalSourceAudio = true);

        await vm.ReloadActiveAsync();

        Assert.Null(vm.Timecode.ExcludedChannel);
        Assert.Null(_waveforms.LastExcludedChannel);
    }

    [Fact]
    public async Task Badge_NamesTheChannelAndStartTimecode()
    {
        _resolver.Track = Track(channel: 1);
        using var vm = MakeVm();

        await vm.ReloadActiveAsync();

        Assert.Equal(LtcBadgeLabel.Text(1, "01:00:00:00", isFiltered: true), vm.Timecode.BadgeText);
    }

    [Fact]
    public async Task FileReadout_FollowsThePlayheadAndBlanksOutsideTheValidExtent()
    {
        _resolver.Track = Track(validFrom: 2, validUntil: 50);
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();

        vm.Timecode.Tick(10);
        Assert.True(vm.Timecode.IsReadoutVisible);
        Assert.Equal("FILE", vm.Timecode.ReadoutPrefix);
        Assert.Equal("01:00:10:00", vm.Timecode.ReadoutText);

        vm.Timecode.Tick(55);
        Assert.Equal(TimecodeReadout.OutOfRange, vm.Timecode.ReadoutText);
        Assert.Equal(2, vm.Waveform.ValidFrom);
        Assert.Equal(50, vm.Waveform.ValidUntil);
    }

    [Fact]
    public async Task NoFileTimecode_ShowsSmpteOnlyWhileLtcOutputIsOn()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();

        vm.Timecode.Tick(1);
        Assert.False(vm.Timecode.IsReadoutVisible);

        vm.LtcOutputEnabled = true;
        vm.Timecode.Tick(1);
        Assert.True(vm.Timecode.IsReadoutVisible);
        Assert.Equal("SMPTE", vm.Timecode.ReadoutPrefix);
        Assert.True(vm.Timecode.ShowsLtcStrip);
    }

    /// <summary>#868 — "Not found" would claim a scan that never happened.</summary>
    [Fact]
    public async Task UnreadableAudio_HasItsOwnStatus_ForTheActiveClipAndForOthers()
    {
        _resolver.FailsToRead = true;
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        var active = vm.ActiveItem!;
        var other = active.DeepClone();
        other.Id = Guid.NewGuid();
        var expected = L.T("Could not read the audio");

        Assert.Equal(expected, vm.Timecode.StatusFor(active));
        Assert.Equal(expected, vm.Timecode.StatusFor(active, await vm.Timecode.ProbeAsync(active, default)));
        Assert.Equal(expected, vm.Timecode.StatusFor(other, await vm.Timecode.ProbeAsync(other, default)));

        _resolver.FailsToRead = false;
        await vm.ReloadActiveAsync();
        Assert.Equal(L.T("Not found"), vm.Timecode.StatusFor(active));
    }

    [Fact]
    public async Task ChoosingNoLtc_IsUndoableAndClearsTheTrack()
    {
        _resolver.Track = Track();
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();

        await vm.Timecode.SelectChannelAsync(vm.Model.ActiveItem!.Id, LtcChannelSelection.Denied);

        Assert.True(vm.Model.ActiveItem!.LtcChannelSelection.DeniesLtc);
        Assert.Null(vm.Timecode.Track);
        Assert.Equal("No LTC", vm.Timecode.StatusFor(vm.Model.ActiveItem));
        vm.UndoCommand.Execute(null);
        Assert.True(vm.Model.ActiveItem!.LtcChannelSelection.IsAuto);
    }

    [Fact]
    public async Task Clear_ForgetsTheRememberedTrack_Redetect_ScansAgain()
    {
        _resolver.Track = Track();
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        var scans = _resolver.DetectCalls;

        await vm.Timecode.ClearAsync(vm.Model.ActiveItem!.Id);
        Assert.Equal(1, vm.Model.ActiveItem!.RememberedLtc?.LtcChannel); // re-scan re-remembers it

        _resolver.Track = null;
        await vm.Timecode.RedetectAsync(vm.Model.ActiveItem!.Id);
        Assert.Null(vm.Model.ActiveItem!.RememberedLtc);
        Assert.True(_resolver.DetectCalls > scans);
        Assert.Equal("Not found", vm.Timecode.StatusFor(vm.Model.ActiveItem));
    }

    [Fact]
    public async Task ShowMode_KeepsTheLtcOfAClip()
    {
        // Edit Media can still be open when Show mode starts (#940).
        _resolver.Track = Track();
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        var item = vm.Model.ActiveItem!.Id;
        vm.EditorMode = EditorModeKind.Show;
        var scans = _resolver.DetectCalls;
        _resolver.Track = null;

        await vm.Timecode.SelectChannelAsync(item, LtcChannelSelection.Denied);
        await vm.Timecode.RedetectAsync(item);
        await vm.Timecode.ClearAsync(item);

        Assert.True(vm.Model.ActiveItem!.LtcChannelSelection.IsAuto);
        Assert.NotNull(vm.Model.ActiveItem!.RememberedLtc);
        Assert.Equal(scans, _resolver.DetectCalls);
    }

    [Fact]
    public async Task MediaRows_CarryAnLtcTagWhenTimecodeIsRemembered()
    {
        _resolver.Track = Track();
        using var vm = MakeVm();

        await vm.ReloadActiveAsync();

        Assert.True(vm.MediaLibrary.Rows[0].HasLtc);
    }

    [Fact]
    public async Task WithoutADecoder_NothingIsDetected()
    {
        using var vm = new DocumentViewModel(CueListDocument.CreateNew(), null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), _waveforms, new InMemorySettingsStore()));

        await vm.ReloadActiveAsync();

        Assert.Null(vm.Timecode.Track);
    }
}

/// <summary>Review findings on the parity delta (#870).</summary>
public sealed class TimecodeReviewRegressionTests
{
    private readonly FakePlaybackEngine _engine = new();
    private readonly FakeWaveformProvider _waveforms = new();
    private readonly FakeStripedTimecodeResolver _resolver = new();
    private readonly FakeMediaPathResolver _paths = new(Path.GetTempPath());

    private static StripedTimecodeTrack Track() => new()
    {
        AnchorTimecode = Timecode.FromFrameCount(30 * 3600, SmpteFramerate.Fps30), LtcChannel = 1
    };

    private DocumentViewModel MakeVm(InMemorySettingsStore? settings = null)
    {
        var document = CueListDocument.CreateNew();
        document.Model.Items.Add(new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } });
        document.Model.Items.Add(new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "gone.wav", Duration = 60 } });
        document.Model.ActiveItemId = document.Model.Items[0].Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            _paths, _waveforms, settings ?? new InMemorySettingsStore(), _resolver, new StripedTimecodeCache()));
    }

    [Fact]
    public async Task SwitchingToMissingMedia_DropsThePreviousClipsTimecodeAndWaveform()
    {
        _resolver.Track = Track();
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        Assert.NotNull(vm.Timecode.BadgeText);
        _paths.Missing.Add("gone.wav");
        _resolver.Track = null;
        var loads = _waveforms.Calls;

        await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]);
        vm.Lyrics.Paste("an edit that re-runs detection");

        Assert.Null(vm.Timecode.BadgeText);
        Assert.Null(vm.Waveform.Data);
        Assert.Equal(loads, _waveforms.Calls); // the old clip is not decoded again
    }

    [Fact]
    public async Task Dispose_StopsDetection()
    {
        _resolver.Track = Track();
        var vm = MakeVm();
        await vm.ReloadActiveAsync();

        vm.Dispose();
        await vm.Timecode.RunAsync();

        Assert.True(vm.Timecode.IsStopped);
    }

    [Fact]
    public async Task CountdownMode_FollowsAnotherWindowsChange()
    {
        var settings = new InMemorySettingsStore();
        using var first = MakeVm(settings);
        using var second = MakeVm(settings);
        await first.ReloadActiveAsync();

        first.Transport.ToggleCountdownMode();
        second.Transport.Tick(0);

        Assert.Equal(first.Transport.CountdownMode, second.Transport.CountdownMode);
    }
}

public sealed class EditMediaProbeTests
{
    [Fact]
    public async Task Probe_ScansTheEditedClip_NotTheActiveOne()
    {
        var resolver = new FakeStripedTimecodeResolver { ChannelCount = 4 };
        var document = CueListDocument.CreateNew();
        var active = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        var other = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "b.wav", Duration = 60 } };
        document.Model.Items.AddRange([active, other]);
        document.Model.ActiveItemId = active.Id;
        using var vm = new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), new InMemorySettingsStore(),
            resolver, new StripedTimecodeCache()));
        await vm.ReloadActiveAsync();
        resolver.Track = new StripedTimecodeTrack { AnchorTimecode = Timecode.FromFrameCount(0, SmpteFramerate.Fps25), LtcChannel = 3 };

        var probe = await vm.Timecode.ProbeAsync(other, CancellationToken.None);

        Assert.Equal(4, probe.ChannelCount);
        Assert.Equal(3, probe.Track!.LtcChannel);
        Assert.StartsWith("Detected", vm.Timecode.StatusFor(other, probe));
    }
}
