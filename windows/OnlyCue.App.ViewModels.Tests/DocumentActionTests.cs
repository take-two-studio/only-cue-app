using OnlyCue.App.ViewModels.Document;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>One dispatcher for every <see cref="KeymapAction"/>, shared by the
/// keyboard, the menus and MIDI (#699) — so a binding means the same thing
/// whichever device fires it.</summary>
public sealed class DocumentActionTests
{
    private readonly FakePlaybackEngine _engine = new();

    private DocumentViewModel MakeVm()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), new InMemorySettingsStore()));
    }

    [Theory]
    [InlineData(EditorModeKind.Show, false)]
    [InlineData(EditorModeKind.Cue, true)]
    public async Task ImportMedia_AppliesOnlyOutsideShowMode(EditorModeKind mode, bool applies)
    {
        using var vm = MakeVm();
        vm.EditorMode = mode;

        Assert.Equal(applies, await vm.PerformAsync(KeymapAction.ImportMedia));
    }

    [Fact]
    public async Task LoadingAClip_SaysWhichOneItIs()
    {
        using var vm = MakeVm();

        await vm.ReloadActiveAsync();

        Assert.Equal(vm.ActiveItem!.Id, _engine.LoadedOptions!.ClipId);
    }

    [Fact]
    public async Task PlayPauseAndJumps()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 10;

        Assert.True(await vm.PerformAsync(KeymapAction.PlayPause));
        Assert.True(_engine.IsPlaying);
        await vm.PerformAsync(KeymapAction.JumpBack);
        Assert.Equal(9, _engine.CurrentTime);
        await vm.PerformAsync(KeymapAction.JumpForward);
        Assert.Equal(10, _engine.CurrentTime);
    }

    [Fact]
    public async Task AddCueActions_RespectHotkeysAndShowMode()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        vm.Model.CuePointTypes[2].Hotkey = 4;

        await vm.PerformAsync(KeymapAction.AddCue);
        await vm.PerformAsync(KeymapAction.AddCueOfType4);
        Assert.Equal(2, vm.Model.ActiveItem!.Cues.Count);
        Assert.Contains(vm.Model.ActiveItem.Cues, cue => cue.TypeId == vm.Model.CuePointTypes[2].Id);

        vm.EditorMode = EditorModeKind.Show;
        await vm.PerformAsync(KeymapAction.AddCue);
        Assert.Equal(2, vm.Model.ActiveItem.Cues.Count);
    }

    [Fact]
    public async Task ViewToggles()
    {
        using var vm = MakeVm();

        await vm.PerformAsync(KeymapAction.ToggleTempoGrid);
        await vm.PerformAsync(KeymapAction.ToggleNotesOverlay);
        await vm.PerformAsync(KeymapAction.ToggleTimelineBreakdown);
        await vm.PerformAsync(KeymapAction.TogglePauseAtEachCue);
        await vm.PerformAsync(KeymapAction.WaveformZoomIn);

        Assert.True(vm.Waveform.ShowTempoGrid);
        Assert.True(vm.ShowNotesOverlay);
        Assert.True(vm.ShowTimelineBreakdown);
        Assert.True(vm.PauseAtEachCue);
        Assert.Equal(2, vm.Waveform.Zoom);
        await vm.PerformAsync(KeymapAction.WaveformZoomReset);
        Assert.Equal(1, vm.Waveform.Zoom);
    }

    [Fact]
    public async Task Go_OnlyFromShowMode_StopAlwaysPauses()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 3;
        vm.AddCueAtPlayheadCommand.Execute(null);
        _engine.CurrentTime = 0;

        Assert.False(await vm.PerformAsync(KeymapAction.Go));
        Assert.False(_engine.IsPlaying);

        vm.EditorMode = EditorModeKind.Show;
        Assert.True(await vm.PerformAsync(KeymapAction.Go));
        Assert.Equal(3, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);

        await vm.PerformAsync(KeymapAction.Stop);
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public async Task Stop_PausesAndReturnsToTheStart()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        _engine.Play();
        _engine.CurrentTime = 10;

        await vm.PerformAsync(KeymapAction.Stop);

        Assert.False(_engine.IsPlaying);
        Assert.Equal(0, _engine.CurrentTime);
    }

    [Fact]
    public async Task ExportCues_RequestsTheSheet()
    {
        using var vm = MakeVm();
        SheetRequest? request = null;
        vm.SheetRequested += (_, r) => request = r;

        await vm.PerformAsync(KeymapAction.ExportCues);

        Assert.Equal(SheetKind.ExportCues, request?.Kind);
    }

    [Fact]
    public async Task RateActions_AreRefusedWhileTimecodeOutputRuns()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        var refused = 0;
        vm.InterlockEngaged += (_, _) => refused++;

        await vm.PerformAsync(KeymapAction.PlaybackRateUp);
        Assert.Equal(1.1, _engine.Rate);

        vm.TimecodeOutputEngaged = true;
        await vm.PerformAsync(KeymapAction.PlaybackRateUp);
        Assert.Equal(1.1, _engine.Rate);
        Assert.Equal(1, refused);
    }
}
