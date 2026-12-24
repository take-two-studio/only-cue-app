using OnlyCue.App.ViewModels.Document;
using OnlyCue.Core.Document;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>macOS 0.32.0 behaviours the first Windows build lacked (spec,
/// "Parity with macOS 0.32.0": P1, P2, P16, P19, P21).</summary>
public sealed class ParityViewModelTests
{
    private readonly FakePlaybackEngine _engine = new();
    private readonly InMemorySettingsStore _settings = new();

    private DocumentViewModel MakeVm()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[1].Id, CueNumber = 1, Time = 10, FadeTime = new FadeTime { FadeIn = 2.5, FadeOut = 1 }, Notes = "House out" });
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 2, Time = 20, Bpm = 120, BeatsPerBar = 4 });
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 3, Time = 30 });
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), _settings));
    }

    [Fact]
    public void P1_MarkersCarryTheirFadeForTheWaveformBand()
    {
        using var vm = MakeVm();

        var marker = vm.Waveform.Markers.Single(m => m.Time == 10);

        Assert.Equal(2.5, marker.FadeSeconds);
        Assert.Equal("#FFD93D", marker.ColorHex);
    }

    [Fact]
    public void P2_OutputPills_ReflectLtcAndMtcState()
    {
        using var vm = MakeVm();

        vm.UpdateOutputStatus(new OutputStatusInput(LtcEnabled: true, LtcComplete: true, LtcRunning: false, LtcError: null,
            MtcEnabled: false, MtcComplete: false, MtcRunning: false, MtcError: null));

        Assert.True(vm.LtcPill.IsVisible);
        Assert.Equal(TimecodeOutputState.Ready, vm.LtcPill.State);
        Assert.Equal("LTC", vm.LtcPill.Text);
        Assert.False(vm.MtcPill.IsVisible);

        vm.UpdateOutputStatus(new OutputStatusInput(true, true, false, "Device lost", true, true, true, null));
        Assert.Equal(TimecodeOutputState.Failed, vm.LtcPill.State);
        Assert.Equal("Device lost", vm.LtcPill.Detail);
        Assert.Equal(TimecodeOutputState.Sending, vm.MtcPill.State);
    }

    [Fact]
    public void P16_SelectingASingleCue_AsksTheWaveformToRevealIt()
    {
        using var vm = MakeVm();
        double? revealed = null;
        vm.Waveform.RevealRequested += (_, time) => revealed = time;

        vm.CueList.SelectOnly(vm.Model.ActiveItem!.Cues[2].Id);

        Assert.Equal(30, revealed);
    }

    [Fact]
    public async Task P19_CountdownInBeats_UsesTheActiveTempo()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 21;

        vm.Transport.ToggleCountdownMode();
        vm.Transport.Tick(21);

        Assert.Equal(CountdownMode.Beats, vm.Transport.CountdownMode);
        Assert.Equal(TransportBar.CountdownLabel(CountdownMode.Beats, 9, new ActiveTempo(120, 4), vm.Model.TimecodeSettings.Framerate), vm.Transport.NextCueText);
        Assert.Equal("beats", _settings.GetString(TransportBar.CountdownModeStorageKey));
    }

    [Fact]
    public async Task P21_NotesOverlay_FollowsItsPreferences()
    {
        _settings.SetData(NotesOverlayPreferences.StorageKey,
            (NotesOverlayPreferences.Default with { ShowCueIdPrefix = true, FontScale = 2, Position = NotesOverlayPosition.Top }).Encoded);
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        vm.ShowNotesOverlay = true;

        vm.TickNow();
        _engine.CurrentTime = 12;
        vm.TickNow();

        Assert.Equal(NotesOverlayText.DisplayText(vm.Model.ActiveItem!.Cues[0], true, "1"), vm.Overlay.Text);
        Assert.Equal(NotesOverlayPosition.Top, vm.Overlay.Position);
        Assert.Equal(NotesOverlayText.FontSize(2), vm.Overlay.FontSize);
    }
}

/// <summary>P8 LTC strip and P15 lyric lane, as the waveform surface sees them.</summary>
public sealed class WaveformLaneTests
{
    private readonly FakePlaybackEngine _engine = new();

    private DocumentViewModel MakeVm()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 }, StartTimecodeFrames = 30 * 60 };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), new InMemorySettingsStore()));
    }

    [Fact]
    public void P8_LtcStrip_AppearsWithLtcOutputAndCarriesTheClipStart()
    {
        using var vm = MakeVm();
        Assert.Null(vm.Waveform.LtcStrip);

        vm.LtcOutputEnabled = true;

        Assert.NotNull(vm.Waveform.LtcStrip);
        Assert.Equal(30 * 60, vm.Waveform.LtcStrip!.StartTimecodeFrames);
        Assert.False(vm.Waveform.LtcStrip.IsMuted);

        vm.Waveform.ToggleLtcMute();
        Assert.True(vm.Model.ActiveItem!.LtcMuted);
        Assert.True(vm.Waveform.LtcStrip!.IsMuted);
    }

    [Fact]
    public void P15_LyricLane_ClickPlacesTheCursorLine_DragRetimes()
    {
        using var vm = MakeVm();
        vm.Lyrics.Paste("one\ntwo");
        Assert.False(vm.Waveform.LyricsEditable);
        vm.EditorMode = EditorModeKind.Lyric;
        Assert.True(vm.Waveform.LyricsEditable);

        vm.Waveform.PlaceLyricAt(7);
        var placed = Assert.Single(vm.Waveform.LyricMarkers);
        Assert.Equal(7, placed.Time);

        vm.Waveform.MoveLyric(placed.Id, 12);
        Assert.Equal(12, Assert.Single(vm.Waveform.LyricMarkers).Time);
    }
}

/// <summary>P7 source audio from the clip menu, P17 Show in Explorer.</summary>
public sealed class MediaRowActionTests
{
    [Fact]
    public void SourceAudio_IsAnUndoableClipSetting_AndRevealResolvesThePath()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        using var vm = new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver("C:\\Shows"), new FakeWaveformProvider(), new InMemorySettingsStore()));

        vm.MediaLibrary.SetPlaysOriginalSourceAudio(item.Id, true);
        Assert.True(vm.Model.Items[0].PlaysOriginalSourceAudio);
        Assert.True(vm.MediaLibrary.Rows[0].PlaysOriginalSourceAudio);
        vm.UndoCommand.Execute(null);
        Assert.False(vm.Model.Items[0].PlaysOriginalSourceAudio);

        Assert.Equal(Path.Combine("C:\\Shows", "a.wav"), vm.MediaLibrary.ResolvePath(item.Id));
    }
}
