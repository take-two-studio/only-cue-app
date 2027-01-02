using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.Core;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>The modal sheets that edit the document — each commits through
/// <c>CueCommands</c>, so each is one undoable step.</summary>
public sealed class SheetViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "onlycue-sheets-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakePlaybackEngine _engine = new();
    private readonly FakeDialogService _dialogs = new();
    private readonly InMemorySettingsStore _settings = new();

    public SheetViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DocumentViewModel MakeVm()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "song.wav", Duration = 60 },
            Cues =
            [
                new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, Time = 1, Name = "A" },
                new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[1].Id, Time = 2, Name = "B" }
            ]
        };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            _dialogs, new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(_dir), new FakeWaveformProvider(), _settings));
    }

    [Fact]
    public void TypeManagement_AddRenameRecolourHotkeyAndDeleteWithReassign()
    {
        using var vm = MakeVm();
        var sheet = new TypeManagementViewModel(vm);
        var before = vm.Model.CuePointTypes.Count;

        sheet.AddType();
        Assert.Equal(before + 1, vm.Model.CuePointTypes.Count);
        var added = sheet.Rows[^1];

        sheet.Rename(added.Id, "Follow Spot");
        sheet.SetColor(added.Id, "#FF6FB5");
        sheet.SetHotkey(added.Id, 7);
        var type = vm.Model.CuePointTypes.Single(t => t.Id == added.Id);
        Assert.Equal(("Follow Spot", "#FF6FB5", (int?)7), (type.Name, type.ColorHex, type.Hotkey));

        var lighting = vm.Model.CuePointTypes[1];
        var plan = sheet.DeletionPlan(lighting.Id);
        Assert.NotNull(plan);
        Assert.Equal(1, plan!.ReferencedCueCount);
        sheet.Delete(lighting.Id);
        Assert.DoesNotContain(vm.Model.CuePointTypes, t => t.Id == lighting.Id);
        Assert.All(vm.Model.ActiveItem!.Cues, cue => Assert.NotEqual(lighting.Id, cue.TypeId));
    }

    [Fact]
    public void TimecodeSettings_ChangesTheProjectFramerate()
    {
        using var vm = MakeVm();
        var sheet = new TimecodeSettingsViewModel(vm);

        sheet.Framerate = SmpteFramerate.Fps25;
        sheet.Apply();

        Assert.Equal(SmpteFramerate.Fps25, vm.Model.TimecodeSettings.Framerate);
        vm.UndoCommand.Execute(null);
        Assert.Equal(SmpteFramerate.Fps30, vm.Model.TimecodeSettings.Framerate);
    }

    [Fact]
    public void DropFrame_IsLabelledAsTheThirtyFpsTimelineItIs()
    {
        // ADR-019: 30 fps with drop-frame labels, not 29.97 (#921). The same texts as on macOS.
        using var vm = MakeVm();
        var sheet = new TimecodeSettingsViewModel(vm) { Framerate = SmpteFramerate.Fps30Drop };

        sheet.Apply();

        Assert.Equal("30 fps DF", vm.Transport.FramerateText);
        Assert.Equal(
            ["24 fps", "25 fps", "30 fps (drop-frame)", "30 fps (non-drop)"],
            TimecodeSettingsViewModel.Framerates.Select(TimecodeSettingsViewModel.Label));
    }

    [Fact]
    public void EditMedia_SavesNameStartTimecodeAndFlags()
    {
        using var vm = MakeVm();
        var item = vm.Model.ActiveItem!;
        var sheet = new EditMediaViewModel(vm, item.Id);

        sheet.AlternateName = "Opening";
        sheet.StartTimecodeText = "01:00:00:00";
        sheet.LtcMuted = true;
        Assert.True(sheet.Save());

        Assert.Equal("Opening", item.AlternateName);
        Assert.Equal(30 * 3600, item.StartTimecodeFrames);
        Assert.True(item.LtcMuted);
    }

    /// <summary>#912: a sheet left open when Show mode starts drops its draft.</summary>
    [Fact]
    public void EditMedia_InShowMode_ClosesWithoutSaving()
    {
        using var vm = MakeVm();
        var item = vm.Model.ActiveItem!;
        var before = item.AlternateName;
        var sheet = new EditMediaViewModel(vm, item.Id) { AlternateName = "Changed during the show" };
        vm.EditorMode = EditorModeKind.Show;

        Assert.True(sheet.Save());

        Assert.Equal(before, vm.Model.ActiveItem!.AlternateName);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void EditMedia_RejectsAMalformedStartTimecode()
    {
        using var vm = MakeVm();
        var sheet = new EditMediaViewModel(vm, vm.Model.ActiveItem!.Id) { StartTimecodeText = "not a timecode" };

        Assert.False(sheet.Save());
        Assert.NotNull(sheet.Error);
    }

    [Fact]
    public void CueNotesTypeAndTempo_Commit()
    {
        using var vm = MakeVm();
        var cue = vm.Model.ActiveItem!.Cues[0];

        new CueNotesViewModel(vm, cue.Id) { Notes = "Blackout on cue" }.Save();
        new CueTypeViewModel(vm, cue.Id) { SelectedTypeId = vm.Model.CuePointTypes[2].Id }.Save();
        var tempo = new CueTempoViewModel(vm, cue.Id) { BpmText = "128", BeatsPerBarText = "3" };
        tempo.Save();

        cue = vm.Model.ActiveItem!.Cues.Single(candidate => candidate.Id == cue.Id);
        Assert.Equal("Blackout on cue", cue.Notes);
        Assert.Equal(vm.Model.CuePointTypes[2].Id, cue.TypeId);
        Assert.Equal(128, cue.Bpm);
        Assert.Equal(3, cue.BeatsPerBar);
    }

    [Fact]
    public void Renumber_NumbersTheSelectionFromStartByInterval()
    {
        using var vm = MakeVm();
        vm.CueList.SetSelection(vm.Model.ActiveItem!.Cues.Select(cue => cue.Id));
        var sheet = new RenumberCuesViewModel(vm) { StartText = "10", IntervalText = "5" };

        Assert.True(sheet.Apply());

        Assert.Equal([10.0, 15.0], vm.Model.ActiveItem!.Cues.Select(cue => cue.CueNumber!.Value));
    }

    [Fact]
    public void Renumber_RejectsANegativeStart()
    {
        using var vm = MakeVm();
        vm.CueList.SetSelection(vm.Model.ActiveItem!.Cues.Select(cue => cue.Id));
        var sheet = new RenumberCuesViewModel(vm) { StartText = "-1.5", IntervalText = "1" };

        Assert.False(sheet.Apply());
        Assert.All(vm.Model.ActiveItem!.Cues, cue => Assert.Null(cue.CueNumber));
    }

    [Fact]
    public async Task CueListTransfer_ExportThenImportIntoAnotherItem()
    {
        using var vm = MakeVm();
        var path = Path.Combine(_dir, "song cues.occues");
        _dialogs.SaveFileAnswers.Enqueue(path);
        Assert.True(await CueTransferActions.ExportAsync(vm));
        Assert.True(File.Exists(path));

        var other = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "song.wav", Duration = 60 } };
        CueCommands.AddItem(other, vm.Document, vm.Undo);
        CueCommands.SetActiveItem(other.Id, vm.Document);
        _dialogs.OpenFileAnswers.Enqueue(path);
        _dialogs.ConfirmAnswers.Enqueue(true);

        Assert.True(await CueTransferActions.ImportAsync(vm));
        Assert.Equal(["A", "B"], vm.Model.ActiveItem!.Cues.Select(cue => cue.Name));
    }

    [Fact]
    public async Task Templates_SaveThenStartANewDocumentFromIt()
    {
        using var vm = MakeVm();
        var path = Path.Combine(_dir, "Theatre.cuelist-template");
        _dialogs.SaveFileAnswers.Enqueue(path);

        Assert.True(await TemplateActions.SaveTemplateAsync(vm));

        var template = TemplateStore.LoadFile(path);
        Assert.Equal(vm.Model.CuePointTypes.Select(t => t.Name), template.CuePointTypes.Select(t => t.Name));
    }
}

/// <summary>Regressions found in review (#870).</summary>
public sealed class SheetReviewRegressionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "onlycue-review-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeDialogService _dialogs = new();

    public SheetReviewRegressionTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DocumentViewModel MakeVm(int cueCount)
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "song.wav", Duration = 60 } };
        for (var i = 0; i < cueCount; i++)
        {
            item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, Time = i + 1, Name = "C" + i, CueNumber = i + 1 });
        }

        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            _dialogs, new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(_dir), new FakeWaveformProvider(), new InMemorySettingsStore()));
    }

    [Fact]
    public async Task ImportCueList_CancelLeavesTheCuesAlone()
    {
        // macOS CueTransferAction offers Replace / Add / Cancel.
        using var vm = MakeVm(2);
        var path = Path.Combine(_dir, "x.occues");
        _dialogs.SaveFileAnswers.Enqueue(path);
        await CueTransferActions.ExportAsync(vm);
        _dialogs.OpenFileAnswers.Enqueue(path);
        _dialogs.ChoiceAnswers.Enqueue(DialogChoice.Cancel);

        Assert.False(await CueTransferActions.ImportAsync(vm));
        Assert.Equal(2, vm.Model.ActiveItem!.Cues.Count);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task ImportCueList_SecondaryAddsToTheExistingCues()
    {
        using var vm = MakeVm(2);
        var path = Path.Combine(_dir, "x.occues");
        _dialogs.SaveFileAnswers.Enqueue(path);
        await CueTransferActions.ExportAsync(vm);
        _dialogs.OpenFileAnswers.Enqueue(path);
        _dialogs.ChoiceAnswers.Enqueue(DialogChoice.Secondary);

        Assert.True(await CueTransferActions.ImportAsync(vm));
        Assert.Equal(4, vm.Model.ActiveItem!.Cues.Count);
    }

    [Fact]
    public async Task PluginExport_WriteFailure_IsReportedInlineNotAsASecondDialog()
    {
        // A nested alert while the export sheet is open deadlocks WinUI's one-dialog rule.
        using var vm = MakeVm(1);
        var notAFolder = Path.Combine(_dir, "file.txt");
        await File.WriteAllTextAsync(notAFolder, "x");
        _dialogs.FolderAnswers.Enqueue(notAFolder);
        var sheet = new Ma2PluginExportViewModel(vm, vm.Model.ActiveItem!);

        Assert.False(await sheet.ExportAsync(DateTimeOffset.UnixEpoch));
        Assert.Empty(_dialogs.Alerts);
        Assert.NotEmpty(sheet.Issues);
    }

    [Fact]
    public async Task TempoDetection_Failure_EndsWithAStatus()
    {
        using var vm = MakeVm(1);
        var sheet = new CueTempoViewModel(vm, vm.Model.ActiveItem!.Cues[0].Id) { Detector = () => throw new IOException("moved") };

        await sheet.DetectAsync();

        Assert.NotNull(sheet.DetectionStatus);
        Assert.NotEqual("Detecting…", sheet.DetectionStatus);
    }

    [Fact]
    public void ReorderInShowMode_KeepsTheRowsInModelOrder()
    {
        using var vm = MakeVm(0);
        CueCommands.AddItem(new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "b.wav" } }, vm.Document, vm.Undo);
        vm.EditorMode = EditorModeKind.Show;
        var before = vm.MediaLibrary.Rows.Select(row => row.Id).ToList();
        vm.MediaLibrary.Rows.Move(0, 1); // the ListView already moved the row

        vm.MediaLibrary.Move(0, 1);

        Assert.Equal(before, vm.MediaLibrary.Rows.Select(row => row.Id));
        Assert.Equal(before, vm.Model.Items.Select(item => item.Id));
    }
}
