using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// The document window's behaviour, mirrored from the macOS <c>DocumentView</c>
/// family (<c>OnlyCue/UI/DocumentView*.swift</c>) and the Gherkin scenarios in
/// #870. Everything here runs headless against fakes.
/// </summary>
public sealed class DocumentViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "onlycue-vm-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakePlaybackEngine _engine = new();
    private readonly FakeDialogService _dialogs = new();
    private readonly ManualTimerFactory _timers = new();
    private readonly FakeMediaPathResolver _resolver;
    private readonly FakeWaveformProvider _waveforms = new();
    private readonly InMemorySettingsStore _settings = new();

    public DocumentViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _resolver = new FakeMediaPathResolver(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DocumentServices Services() => new(
        _dialogs, new InlineDispatcher(), _timers, _engine, _resolver, _waveforms, _settings);

    private DocumentViewModel MakeVm(CueListDocument? document = null, string? path = null) =>
        new(document ?? CueListDocument.CreateNew(), path, Services());

    private static CueListDocument DocumentWithItems(params string[] names)
    {
        var document = CueListDocument.CreateNew();
        foreach (var name in names)
        {
            document.Model.Items.Add(new MediaItem
            {
                Id = Guid.NewGuid(),
                Media = new MediaReference { DisplayName = name, Kind = MediaKind.Audio, Duration = 120 }
            });
        }

        document.Model.ActiveItemId = document.Model.Items.FirstOrDefault()?.Id;
        return document;
    }

    private static List<Cue> ActiveCues(DocumentViewModel vm) => vm.Document.Model.ActiveItem?.Cues ?? [];

    [Fact]
    public void NewDocument_IsUntitledAndClean()
    {
        using var vm = MakeVm();

        Assert.Equal("Untitled", vm.DisplayName);
        Assert.False(vm.IsDirty);
        Assert.Equal(EditorModeKind.Cue, vm.EditorMode);
        Assert.Equal("Cue Mode", vm.Subtitle);
        Assert.False(vm.HasActiveItem);
    }

    [Fact]
    public async Task OpeningADocumentWithAnActiveItem_LoadsItsMedia()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));

        await vm.ReloadActiveAsync();

        Assert.Equal(Path.Combine(_dir, "song.wav"), _engine.LoadedPath);
        Assert.Equal(1, _waveforms.Calls);
        Assert.NotNull(vm.Waveform.Data);
    }

    [Fact]
    public async Task MissingMedia_OffersRelink()
    {
        _resolver.Missing.Add("song.wav");
        _dialogs.ConfirmAnswers.Enqueue(false);
        using var vm = MakeVm(DocumentWithItems("song.wav"));

        await vm.ReloadActiveAsync();

        Assert.Null(_engine.LoadedPath);
        var prompt = Assert.Single(_dialogs.Confirms);
        Assert.Equal("Missing media", prompt.Title);
        Assert.Contains("song.wav", prompt.Message);
    }

    [Fact]
    public async Task AddCue_AtThePlayhead_IsListedAndUndoable()
    {
        // Scenario: plan cues against media
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 5.25;

        vm.AddCueAtPlayheadCommand.Execute(null);

        var cue = Assert.Single(ActiveCues(vm));
        Assert.Equal(5.25, cue.Time, 3);
        Assert.Single(vm.CueList.Rows);
        Assert.Single(vm.Waveform.Markers);
        Assert.True(vm.IsDirty);

        vm.UndoCommand.Execute(null);

        Assert.Empty(ActiveCues(vm));
        Assert.Empty(vm.CueList.Rows);
        Assert.False(vm.IsDirty);

        vm.RedoCommand.Execute(null);
        Assert.Single(ActiveCues(vm));
    }

    [Fact]
    public async Task AddCue_IsRefusedInShowMode()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        vm.EditorMode = EditorModeKind.Show;

        vm.AddCueAtPlayheadCommand.Execute(null);
        vm.AddCueOfType(0);

        Assert.Empty(ActiveCues(vm));
        Assert.Equal("Show Mode", vm.Subtitle);
    }

    [Fact]
    public async Task AddCueOfType_UsesTheTypeBoundToThatDigit()
    {
        var document = DocumentWithItems("song.wav");
        var lighting = document.Model.CuePointTypes[1];
        lighting.Hotkey = 3;
        using var vm = MakeVm(document);
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 2;

        vm.AddCueOfType(3);

        Assert.Equal(lighting.Id, Assert.Single(ActiveCues(vm)).TypeId);
    }

    [Fact]
    public async Task SwitchingItems_DoesNotDirtyTheDocument()
    {
        // macOS setActiveItem registers no undo, so it never dirties the document.
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();

        await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]);

        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task SwitchingItems_ClearsTheCueSelection()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        vm.AddCueAtPlayheadCommand.Execute(null);
        vm.CueList.SelectOnly(ActiveCues(vm)[0].Id);

        await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]);

        Assert.Empty(vm.CueList.SelectedIds);
        Assert.Equal(Path.Combine(_dir, "b.wav"), _engine.LoadedPath);
    }

    // MARK: - Show mode locks the media list (#912)

    [Fact]
    public async Task ShowMode_WhilePlaying_IgnoresAnotherSong()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        var playing = vm.Model.ActiveItemId;
        vm.EditorMode = EditorModeKind.Show;
        _engine.Play();
        var rebuilds = 0;
        vm.MediaLibrary.Rows.CollectionChanged += (_, _) => rebuilds++;

        Assert.False(await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]));

        Assert.Equal(playing, vm.Model.ActiveItemId);
        Assert.True(_engine.IsPlaying);
        Assert.Equal(Path.Combine(_dir, "a.wav"), _engine.LoadedPath);
        Assert.Equal(0, rebuilds); // new rows would scroll the list to the start (#940)
    }

    [Theory]
    [InlineData(EditorModeKind.Show, false)]
    [InlineData(EditorModeKind.Cue, true)]
    public async Task AnotherSong_CanBeChosen_WhilePausedOrOutsideShowMode(EditorModeKind mode, bool isPlaying)
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        vm.EditorMode = mode;
        if (isPlaying)
        {
            _engine.Play();
        }

        Assert.True(await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]));

        Assert.Equal(vm.Model.Items[1].Id, vm.Model.ActiveItemId);
    }

    [Fact]
    public async Task TheMediaList_IsBuiltAnewOnlyForOtherSongsOrAnotherOrder()
    {
        // New rows scroll the list to the start (#1004).
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        var rebuilds = 0;
        vm.MediaLibrary.Rows.CollectionChanged += (_, _) => rebuilds++;

        vm.AddCueAtPlayheadCommand.Execute(null);
        await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[1]);
        vm.EditorMode = EditorModeKind.Show;
        vm.EditorMode = EditorModeKind.Cue;
        vm.MediaLibrary.SetColor(vm.Model.Items[1].Id, "#FF6B6B");

        Assert.Equal(0, rebuilds);
        Assert.Equal(1, vm.MediaLibrary.Rows[0].CueCount); // but the rows are up to date
        Assert.True(vm.MediaLibrary.Rows[1].IsActive);
        Assert.Equal("#FF6B6B", vm.MediaLibrary.Rows[1].ColorHex);

        string[] Songs() => [.. vm.MediaLibrary.Rows.Select(row => row.Name)];
        CueCommands.ReorderItems([0], 2, vm.Document, vm.Undo);
        Assert.Equal(["b.wav", "a.wav"], Songs());
        vm.UndoCommand.Execute(null);
        Assert.Equal(["a.wav", "b.wav"], Songs());
        vm.MediaLibrary.Remove(vm.Model.Items[0].Id);
        Assert.Equal(["b.wav"], Songs());
    }

    // MARK: - The gap between two songs (#941)

    public enum SongChange
    {
        AutoNext,
        NextSong,
        PreviousSong
    }

    /// <summary>Four songs, the second one just ended, in Show mode. The load of the
    /// next one waits for the returned gate.</summary>
    private async Task<(DocumentViewModel Vm, TaskCompletionSource Gate, Task Change)> StartSongChange(SongChange change)
    {
        var document = DocumentWithItems("a.wav", "b.wav", "c.wav", "d.wav");
        document.Model.ActiveItemId = document.Model.Items[1].Id;
        document.Model.PlaybackMode = PlaybackMode.AutoNext;
        var vm = MakeVm(document);
        await vm.ReloadActiveAsync();
        vm.EditorMode = EditorModeKind.Show;
        var gate = _engine.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = change == SongChange.AutoNext
            ? vm.HandleMediaEndedAsync()
            : vm.StepSongAsync(forward: change == SongChange.NextSong);
        return (vm, gate, running);
    }

    [Theory]
    [InlineData(SongChange.AutoNext, 2)]
    [InlineData(SongChange.NextSong, 2)]
    [InlineData(SongChange.PreviousSong, 0)]
    public async Task ShowMode_WhileTheNextSongLoads_IgnoresAnotherSong(SongChange change, int expected)
    {
        var (vm, gate, running) = await StartSongChange(change);
        using var _ = vm;
        Assert.False(_engine.IsPlaying);

        // Not awaited yet: a click that switches songs would wait for the gate.
        var click = vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[3]);
        gate.SetResult();
        await Task.WhenAll(running, click).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(vm.Model.Items[expected].Id, vm.Model.ActiveItemId);
        Assert.Equal(Path.Combine(_dir, vm.Model.Items[expected].Media.DisplayName), _engine.LoadedPath);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task CueMode_WhileTheNextSongLoads_SwitchesSongs()
    {
        var (vm, gate, running) = await StartSongChange(SongChange.NextSong);
        using var _ = vm;
        vm.EditorMode = EditorModeKind.Cue;

        var click = vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[3]);
        gate.SetResult();
        await Task.WhenAll(running, click).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(vm.Model.Items[3].Id, vm.Model.ActiveItemId);
        Assert.Equal(Path.Combine(_dir, "d.wav"), _engine.LoadedPath);
        Assert.False(_engine.IsPlaying);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowMode_AfterTheNextSongFailsToLoad_AnotherSongCanBeChosen(bool isMissing)
    {
        if (isMissing)
        {
            _resolver.Missing.Add("c.wav");
        }

        var (vm, gate, running) = await StartSongChange(SongChange.NextSong);
        using var _ = vm;
        gate.TrySetException(new IOException("cannot be read"));
        await running;
        _engine.LoadGate = null;

        await vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[3]);

        Assert.Equal(vm.Model.Items[3].Id, vm.Model.ActiveItemId);
    }

    [Fact]
    public async Task ShowMode_WhenTheNextSongIsPausedAgain_AnotherSongCanBeChosen()
    {
        // The song plays before its waveform is drawn, which can take much longer.
        var (vm, gate, running) = await StartSongChange(SongChange.NextSong);
        using var _ = vm;
        var waveform = _waveforms.Gate = new TaskCompletionSource();
        gate.SetResult();
        await WaitFor(() => _engine.IsPlaying);
        _engine.Pause();

        var activating = vm.MediaLibrary.ActivateAsync(vm.MediaLibrary.Rows[3]);
        waveform.SetResult();
        await Task.WhenAll(running, activating).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(vm.Model.Items[3].Id, vm.Model.ActiveItemId);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Theory]
    [InlineData(EditorModeKind.Show, false)]
    [InlineData(EditorModeKind.Cue, true)]
    public void ColorAndSourceAudio_ChangeOnlyOutsideShowMode(EditorModeKind mode, bool changes)
    {
        using var vm = MakeVm(DocumentWithItems("a.wav"));
        var item = vm.Model.Items[0];
        vm.EditorMode = mode;

        vm.MediaLibrary.SetColor(item.Id, "#FF6B6B");
        vm.MediaLibrary.SetPlaysOriginalSourceAudio(item.Id, true);

        Assert.Equal(changes ? "#FF6B6B" : null, vm.Model.Items[0].ColorHex);
        Assert.Equal(changes, vm.Model.Items[0].PlaysOriginalSourceAudio);
        Assert.Equal(changes, vm.IsDirty);
    }

    [Theory]
    [InlineData(EditorModeKind.Show, 0)]
    [InlineData(EditorModeKind.Cue, 2)]
    public async Task Import_WorksOnlyOutsideShowMode(EditorModeKind mode, int imports)
    {
        using var vm = MakeVm();
        var imported = 0;
        vm.MediaLibrary.Importer = _ =>
        {
            imported++;
            return Task.FromResult<string?>(null);
        };
        _dialogs.OpenFilesAnswers.Enqueue(["picked.wav"]);
        vm.EditorMode = mode;

        await vm.MediaLibrary.ImportAsync();
        await vm.MediaLibrary.ImportPathsAsync(["dropped.wav"]);

        Assert.Equal(imports, imported);
        // Refused before the file picker opens, not after.
        Assert.Equal(imports == 0 ? 1 : 0, _dialogs.OpenFilesAnswers.Count);
    }

    [Fact]
    public void ShowMode_RefusesEditMedia_ButOpensOtherSheets()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav"));
        var requested = new List<SheetKind>();
        vm.SheetRequested += (_, request) => requested.Add(request.Kind);

        vm.RequestSheet(SheetKind.EditMedia, vm.Model.Items[0].Id);
        vm.EditorMode = EditorModeKind.Show;
        vm.RequestSheet(SheetKind.EditMedia, vm.Model.Items[0].Id);
        vm.RequestSheet(SheetKind.SendToMa2);

        Assert.Equal([SheetKind.EditMedia, SheetKind.SendToMa2], requested);
    }

    // MARK: - Letting go of the media for a moment (#978)

    [Theory]
    [InlineData(PlaybackMode.PlayOnce, 5)]
    [InlineData(PlaybackMode.Loop, 120)] // ended just before
    [InlineData(PlaybackMode.AutoNext, 120)]
    public async Task AReleasedSong_IsPausedWhereItWas(PlaybackMode mode, double position)
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        vm.SetPlaybackMode(mode);
        await vm.ReloadActiveAsync();
        _engine.Play();
        _engine.CurrentTime = position;

        await vm.ReleaseMedia()();

        Assert.EndsWith("a.wav", _engine.LoadedPath);
        Assert.Equal(position, _engine.CurrentTime);
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public async Task AReleasedSong_LeavesASongAlone_ThatWasChosenMeanwhile()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 5;
        var reload = vm.ReleaseMedia();
        CueCommands.SetActiveItem(vm.Model.Items[1].Id, vm.Document);
        _engine.Play();
        _engine.Log.Clear();

        await reload();

        Assert.Empty(_engine.Log);
        Assert.EndsWith("b.wav", _engine.LoadedPath);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task AReleasedSong_LeavesASongAlone_ThatWasChosenDuringTheSeek()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav", "b.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 5;
        var gate = _engine.SeekGate = new TaskCompletionSource();
        var reloading = vm.ReleaseMedia()();
        CueCommands.SetActiveItem(vm.Model.Items[1].Id, vm.Document);
        var waveforms = _waveforms.Calls;

        gate.SetResult();
        await reloading;

        Assert.EndsWith("b.wav", _engine.LoadedPath);
        Assert.Equal(waveforms, _waveforms.Calls); // else the waveform of the new song is given up
    }

    [Fact]
    public async Task AReleasedSong_StaysClosed_WhenItsProjectWasClosedMeanwhile()
    {
        var vm = MakeVm(DocumentWithItems("a.wav"));
        await vm.ReloadActiveAsync();
        var reload = vm.ReleaseMedia();
        vm.Dispose();
        _engine.Log.Clear();

        await reload();

        Assert.Empty(_engine.Log);
    }

    [Fact]
    public void ReleasingASongThatIsStarting_EndsItsStart()
    {
        using var vm = MakeVm(DocumentWithItems("a.wav"));
        _engine.LoadGate = new TaskCompletionSource();
        _ = vm.ReloadActiveAsync(playWhenLoaded: true);
        Assert.True(vm.IsStartingSong);

        _ = vm.ReleaseMedia();

        Assert.False(vm.IsStartingSong); // else Show mode would refuse every other song
    }

    [Fact]
    public async Task DeleteSelected_RemovesEverySelectedCue()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        foreach (var time in new[] { 1.0, 2.0, 3.0 })
        {
            _engine.CurrentTime = time;
            vm.AddCueAtPlayheadCommand.Execute(null);
        }

        vm.CueList.SelectOnly(ActiveCues(vm)[0].Id);
        vm.CueList.ToggleSelection(ActiveCues(vm)[2].Id);
        vm.DeleteSelectedCuesCommand.Execute(null);

        Assert.Equal([2.0], ActiveCues(vm).Select(cue => cue.Time));
    }

    [Theory]
    [InlineData(EditorModeKind.Lyric)]
    [InlineData(EditorModeKind.Show)]
    public async Task DeleteSelected_OnlyInCueMode(EditorModeKind mode)
    {
        // The selection stays when the mode changes, but the cue list is hidden in Lyric mode.
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        vm.AddCueAtPlayheadCommand.Execute(null);
        vm.CueList.SelectOnly(ActiveCues(vm)[0].Id);

        vm.EditorMode = mode;
        vm.DeleteSelectedCuesCommand.Execute(null);

        Assert.Single(ActiveCues(vm));
    }

    [Fact]
    public async Task StepNextAndPreviousCue_SeekThePlayhead()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        foreach (var time in new[] { 4.0, 8.0 })
        {
            _engine.CurrentTime = time;
            vm.AddCueAtPlayheadCommand.Execute(null);
        }

        _engine.CurrentTime = 0;
        await vm.StepCueAsync(forward: true);
        Assert.Equal(4.0, _engine.CurrentTime);
        await vm.StepCueAsync(forward: true);
        Assert.Equal(8.0, _engine.CurrentTime);
        await vm.StepCueAsync(forward: false);
        Assert.Equal(4.0, _engine.CurrentTime);
    }

    [Fact]
    public async Task Go_InShowMode_SeeksToTheNextCueAndPlays()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 6;
        vm.AddCueAtPlayheadCommand.Execute(null);
        _engine.CurrentTime = 1;
        vm.EditorMode = EditorModeKind.Show;

        await vm.GoAsync();

        Assert.Equal(6, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task PauseAtEachCue_PausesWhenThePlayheadCrossesACue()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 3;
        vm.AddCueAtPlayheadCommand.Execute(null);
        vm.PauseAtEachCue = true;
        _engine.CurrentTime = 2.9;
        _engine.Play();
        _timers.TickAll();

        _engine.CurrentTime = 3.05;
        _timers.TickAll();

        Assert.False(_engine.IsPlaying);
        Assert.Equal([ActiveCues(vm)[0].Id], vm.CueList.SelectedIds);
    }

    [Fact]
    public async Task MediaEnd_LoopRestartsAndAutoNextAdvances()
    {
        var document = DocumentWithItems("a.wav", "b.wav");
        document.Model.PlaybackMode = PlaybackMode.Loop;
        using var vm = MakeVm(document);
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 119;

        await vm.HandleMediaEndedAsync();
        Assert.Equal(0, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);

        document.Model.PlaybackMode = PlaybackMode.AutoNext;
        await vm.HandleMediaEndedAsync();
        Assert.Equal(document.Model.Items[1].Id, document.Model.ActiveItemId);
        Assert.Equal(Path.Combine(_dir, "b.wav"), _engine.LoadedPath);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task Save_AsksForAPath_WritesAnEnvelopeAndCleans()
    {
        var target = Path.Combine(_dir, "show.cuelist");
        _dialogs.SaveFileAnswers.Enqueue(target);
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        vm.AddCueAtPlayheadCommand.Execute(null);

        var saved = await vm.SaveAsync();

        Assert.True(saved);
        Assert.False(vm.IsDirty);
        Assert.Equal("show.cuelist", vm.DisplayName);
        var reopened = CueListDocument.DecodeModel(await File.ReadAllBytesAsync(target));
        Assert.Single(reopened.Items[0].Cues);
    }

    [Fact]
    public async Task CloseRequest_WithUnsavedChanges_AsksAndHonoursCancel()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        vm.AddCueAtPlayheadCommand.Execute(null);
        _dialogs.SaveChangesAnswers.Enqueue(SaveChangesChoice.Cancel);

        Assert.False(await vm.ConfirmCloseAsync());

        _dialogs.SaveChangesAnswers.Enqueue(SaveChangesChoice.DontSave);
        Assert.True(await vm.ConfirmCloseAsync());
    }

    [Fact]
    public async Task TimerTick_UpdatesTheTransportReadouts()
    {
        var document = DocumentWithItems("song.wav");
        document.Model.TimecodeSettings.Framerate = SmpteFramerate.Fps25;
        using var vm = MakeVm(document);
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 61.5;

        _timers.TickAll();

        Assert.Equal("00:01:01:13", vm.Transport.CurrentTimecode);
        Assert.Equal("00:02:00:00", vm.Transport.TotalTimecode);
    }

    [Fact]
    public async Task CueRow_InvalidNumber_IsRejectedWithTheValidatorMessage()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        _engine.CurrentTime = 1;
        vm.AddCueAtPlayheadCommand.Execute(null);
        var row = Assert.Single(vm.CueList.Rows);

        var error = row.CommitNumber("abc");

        Assert.NotNull(error);
        Assert.Null(ActiveCues(vm)[0].CueNumber);
        Assert.Null(row.CommitNumber("2.5"));
        Assert.Equal(2.5, ActiveCues(vm)[0].CueNumber);
        Assert.Equal("2.5", vm.CueList.Rows[0].NumberText);
    }

    [Fact]
    public async Task CueRow_NameAndFadeEdits_ReachTheModel()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();
        vm.AddCueAtPlayheadCommand.Execute(null);

        vm.CueList.Rows[0].CommitName("Lights Up");
        vm.CueList.Rows[0].CommitFade("1.5");

        Assert.Equal("Lights Up", ActiveCues(vm)[0].Name);
        Assert.Equal(1.5, ActiveCues(vm)[0].FadeTime.FadeIn);
        Assert.Equal("Lights Up", vm.CueList.Rows[0].Name);
    }

    [Fact]
    public async Task PlayPause_TogglesTheEngine()
    {
        using var vm = MakeVm(DocumentWithItems("song.wav"));
        await vm.ReloadActiveAsync();

        vm.PlayPauseCommand.Execute(null);
        Assert.True(_engine.IsPlaying);
        vm.PlayPauseCommand.Execute(null);
        Assert.False(_engine.IsPlaying);
    }
}
