using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using static OnlyCue.Core.Tests.ShowControl.Ma2.Ma2TestFixtures;

namespace OnlyCue.Core.Tests.ShowControl.Ma2;

/// <summary>
/// Pins the decision logic of Swift <c>MA2BatchPushModel</c> and the copy in
/// <c>MA2BatchPushSheet</c> (<c>MA2BatchPushModel.swift</c>, <c>MA2BatchPushSheet.swift</c> in <c>OnlyCue/UI</c>). The Swift
/// side has no XCTest for it (it is covered by the batch-sheet UI tests); these are
/// written against the Swift source.
/// </summary>
public sealed class Ma2BatchPushModelTests
{
    private static Ma2BatchPushModel.SongInput Input(MediaItem item, Ma2PushTarget? saved = null) =>
        new(item.Id, item.ResolvedName, item.Cues, saved);

    [Fact]
    public void Init_AllocatesFreeSlots_AroundSavedOnes_AndChecksThePreselectedSong()
    {
        var a = Item("A.wav", [Cue(1)]);
        var b = Item("B.wav", [Cue(1)]);
        var c = Item("C.wav", [Cue(1)]);

        var model = new Ma2BatchPushModel(
            [Input(a), Input(b, Target(1, 4, 2, 7)), Input(c)],
            activeItemId: a.Id,
            preselect: c.Id);

        Assert.Equal(["2", "1", "3"], model.Rows.Select(row => row.SlotText));
        Assert.Equal(["", "2.7", ""], model.Rows.Select(row => row.ExecutorText));
        Assert.Equal([false, false, true], model.Rows.Select(row => row.IsSelected));
        Assert.Equal(c.Id, model.ScrollTarget);
        Assert.Empty(model.IncludedTypeIds);
    }

    [Fact]
    public void Init_FallsBackToTheActiveSong()
    {
        var a = Item("A.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a)], activeItemId: a.Id, preselect: null);
        Assert.True(model.Rows[0].IsSelected);
        Assert.Equal(a.Id, model.ScrollTarget);
    }

    [Fact]
    public void Target_ParsesTheFields_AndKeepsTheSavedRest()
    {
        var a = Item("A.wav", [Cue(1)]);
        var saved = Target(9, 4, 1, 1, Ma2TimecodeCommand.Go, sequenceName: "Intro");
        var model = new Ma2BatchPushModel([Input(a, saved)], a.Id, null);
        var typeId = Guid.NewGuid();
        model.IncludedTypeIds.Add(typeId);
        model.Rows[0].SlotText = "12";
        model.Rows[0].ExecutorText = "3.5";

        var target = model.Target(model.Rows[0]);

        Assert.Equal(12, target.SequenceSlot);
        Assert.Equal(4, target.TimecodeSlot);
        Assert.Equal((3, 5), target.Executor);
        Assert.Equal(Ma2TimecodeCommand.Go, target.TimecodeCommand);
        Assert.Equal([typeId], target.IncludedTypeIds);
        Assert.Equal("Intro", target.SequenceName);
    }

    [Fact]
    public void Target_UnparseableSlot_IsZero_AndBlocksThePush()
    {
        var a = Item("A.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a)], a.Id, null);
        model.Rows[0].SlotText = "x";
        Assert.Equal(0, model.Target(model.Rows[0]).SequenceSlot);
        Assert.False(model.CanPush);
    }

    [Fact]
    public void CanPush_NeedsASelection_ValidTargets_AndAClearPreflight()
    {
        var a = Item("A.wav", [Cue(1)]);
        var b = Item("B.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a), Input(b)], null, null);
        Assert.False(model.CanPush);

        model.Rows[0].IsSelected = true;
        Assert.True(model.CanPush);

        model.Rows[1].IsSelected = true;
        model.Rows[1].SlotText = model.Rows[0].SlotText;
        Assert.False(model.CanPush);
        Assert.Equal(
            ["Sequence slot 1 is used by 2 songs — give each a unique slot."],
            model.PreflightMessages());
    }

    [Fact]
    public void PreflightMessages_NameTheSong_ForPerSongIssues_AfterCrossIssues()
    {
        var a = Item("A.wav", [Cue(2), Cue(2)], alternateName: "Alpha");
        var b = Item("B.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a), Input(b)], null, null);
        model.Rows[0].IsSelected = true;
        model.Rows[1].IsSelected = true;
        model.Rows[0].ExecutorText = "1.1";
        model.Rows[1].ExecutorText = "1.1";

        Assert.Equal(
            [
                "Executor 1.1 is used by 2 songs — give each a unique executor.",
                "Alpha: Cue number 2 is used by 2 cues."
            ],
            model.PreflightMessages());
    }

    [Fact]
    public void RowStatusText_CountsCues_AndWarnsAboutAutoNumbering()
    {
        var model = new Ma2BatchPushModel(
            [Input(Item("A.wav", [Cue(1)])), Input(Item("B.wav", [Cue(1), Cue(null), Cue(null)]))], null, null);
        Assert.Equal("1 cue", model.Rows[0].StatusText);
        Assert.Equal("3 cues · 2 will be auto-numbered", model.Rows[1].StatusText);
        Assert.Equal(2, model.Rows[1].UnnumberedCount);
    }

    [Fact]
    public void HeaderAndButtonCopy()
    {
        var a = Item("A.wav", [Cue(1)]);
        var b = Item("B.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a), Input(b)], a.Id, null);

        Assert.Equal("1 of 2 songs selected  ·  no console configured", model.HeaderText(""));
        Assert.Equal("1 of 2 songs selected  ·  10.0.0.2", model.HeaderText("10.0.0.2"));
        Assert.Equal("Push 1 song…", model.PushButtonTitle);
        model.Rows[1].IsSelected = true;
        Assert.Equal("Push 2 songs…", model.PushButtonTitle);
    }

    [Fact]
    public void ProgressCopy()
    {
        Assert.Equal("queued", Ma2BatchPushModel.ProgressNote(Ma2StepState.Pending));
        Assert.Equal("pushing…", Ma2BatchPushModel.ProgressNote(Ma2StepState.Running));
        Assert.Equal("done", Ma2BatchPushModel.ProgressNote(Ma2StepState.Done));
        Assert.Equal("Error #1", Ma2BatchPushModel.ProgressNote(Ma2StepState.Failed("Error #1")));
        Assert.Equal("2 done · 1 failed", Ma2BatchPushModel.SummaryText(succeeded: 2, failed: 1));
    }

    [Fact]
    public void TargetsToPersist_AreOnlyTheSongsThatReachedTheConsole()
    {
        var a = Item("A.wav", [Cue(1)]);
        var b = Item("B.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a), Input(b)], null, null);
        model.Rows[0].IsSelected = true;
        model.Rows[1].IsSelected = true;
        var targets = model.SelectedTargets();
        IReadOnlyList<Ma2SongProgress> progress =
        [
            new(a.Id, "A", Ma2StepState.Done),
            new(b.Id, "B", Ma2StepState.Failed("Error #201"))
        ];

        var persisted = Ma2BatchPushModel.TargetsToPersist(progress, targets);

        Assert.Equal([a.Id], persisted.Keys);
        Assert.Equal(1, persisted[a.Id].SequenceSlot);
    }

    [Fact]
    public void ForProject_BuildsOneRowPerSong_FromTheDocument()
    {
        var a = Item("A.wav", [Cue(1)], alternateName: "Alpha");
        var b = Item("B.wav", [Cue(1)]);
        b.Ma2PushTarget = Target(7, 1, 1, 2);
        var project = new ProjectModel { Items = [a, b], ActiveItemId = a.Id };

        var model = Ma2BatchPushModel.ForProject(project, preselect: b.Id);

        Assert.Equal(["Alpha", "B.wav"], model.Rows.Select(row => row.Name));
        Assert.Equal(["1", "7"], model.Rows.Select(row => row.SlotText));
        Assert.Equal("1.2", model.Rows[1].ExecutorText);
        Assert.Equal([false, true], model.Rows.Select(row => row.IsSelected));
    }

    [Fact]
    public void Selections_PairEachSelectedSongWithItsTarget()
    {
        var a = Item("A.wav", [Cue(1)]);
        var b = Item("B.wav", [Cue(1)]);
        var model = new Ma2BatchPushModel([Input(a), Input(b)], b.Id, null);
        var selections = model.Selections();
        Assert.Single(selections);
        Assert.Equal(b.Id, selections[0].ItemId);
        Assert.Equal(2, selections[0].Target.SequenceSlot);
    }
}

/// <summary>Pins the shared target form of Swift <c>MA2PushSheet</c> /
/// <c>MA2PluginExportSheet</c> and the item routing of the two presenters.</summary>
public sealed class Ma2TargetFormTests
{
    [Fact]
    public void From_UnsavedItem_StartsAtSlotOne_WithASanitizedName()
    {
        var item = Item("Song – Intro.wav", [Cue(1)]);
        var form = Ma2TargetForm.From(item);

        Assert.Equal(1, form.SequenceSlot);
        Assert.Equal(1, form.TimecodeSlot);
        Assert.Equal(1, form.ExecutorPage);
        Assert.Equal(1, form.ExecutorNumber);
        Assert.Equal(Ma2TimecodeCommand.Goto, form.TimecodeCommand);
        Assert.Empty(form.IncludedTypeIds);
        Assert.Equal(Ma2Name.Sanitize(item.ResolvedName, 1), form.SequenceName);
    }

    [Fact]
    public void From_SavedTarget_RestoresIt_AndDefaultsAnUnassignedExecutor()
    {
        var typeId = Guid.NewGuid();
        var item = Item("A.wav", [Cue(1)]);
        item.Ma2PushTarget = Target(18, 3, null, null, Ma2TimecodeCommand.Go, [typeId], "Opening");

        var form = Ma2TargetForm.From(item);

        Assert.Equal(18, form.SequenceSlot);
        Assert.Equal(3, form.TimecodeSlot);
        Assert.Equal(1, form.ExecutorPage);
        Assert.Equal(1, form.ExecutorNumber);
        Assert.Equal(Ma2TimecodeCommand.Go, form.TimecodeCommand);
        Assert.Equal([typeId], form.IncludedTypeIds);
        Assert.Equal("Opening", form.SequenceName);
    }

    [Fact]
    public void CurrentTarget_TreatsAnEmptyNameAsDerived()
    {
        var form = Ma2TargetForm.From(Item("A.wav", [Cue(1)]));
        form.SequenceName = "";
        Assert.Null(form.CurrentTarget().SequenceName);
        form.SequenceName = "X";
        Assert.Equal("X", form.CurrentTarget().SequenceName);
    }

    [Fact]
    public void IsConfigurationValid_NeedsAValidTargetAndPort()
    {
        var form = Ma2TargetForm.From(Item("A.wav", [Cue(1)]));
        Assert.True(form.IsConfigurationValid(30000));
        Assert.False(form.IsConfigurationValid(0));
        Assert.False(form.IsConfigurationValid(70000));
        form.SequenceSlot = 0;
        Assert.False(form.IsConfigurationValid(30000));
    }

    [Fact]
    public void ResolveItem_PrefersTheRequestedItem_ThenTheActiveOne()
    {
        var a = Item("A.wav", []);
        var b = Item("B.wav", []);
        var model = new ProjectModel { Items = [a, b], ActiveItemId = a.Id };

        Assert.Same(b, Ma2TargetForm.ResolveItem(model, b.Id));
        Assert.Same(a, Ma2TargetForm.ResolveItem(model, null));
        Assert.Null(Ma2TargetForm.ResolveItem(model, Guid.NewGuid()));
    }
}
