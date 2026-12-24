using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Planning;
using OnlyCue.Core.Tempo;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>CueCommandsBatchRetimeTests</c>, <c>CueCommandsDuplicateTests</c>,
/// <c>CueCommandsRenumberTests</c>, <c>CueCommandsSetTypeForSelectedTests</c>,
/// <c>CueCommandsAutoFillTests</c> and <c>CueCommandsGridTests</c>.
/// </summary>
public sealed class CueCommandsBatchTests
{
    private static HashSet<Guid> Ids(params Guid[] ids) => [.. ids];

    private static HashSet<Guid> AllIds(CueListDocument document) => [.. ActiveCues(document).Select(cue => cue.Id)];

    private static CueListDocument WithCuesAt(params double[] times)
    {
        var document = DocumentWithItem(120);
        foreach (var time in times)
        {
            CueCommands.AddCueAtPlayhead(time, document, null);
        }

        return document;
    }

    private static Guid IdAt(CueListDocument document, double time) =>
        ActiveCues(document).Single(cue => Math.Abs(cue.Time - time) < 0.0001).Id;

    private static double? NumberAt(CueListDocument document, double time) =>
        ActiveCues(document).First(cue => Math.Abs(cue.Time - time) < 0.0001).CueNumber;

    // MARK: - nudge / snap (CueCommandsBatchRetimeTests)

    [Fact]
    public void NudgeCues_ShiftsEverySelectedCueAndLeavesOthers()
    {
        var document = WithCuesAt(10, 20, 30);
        Guid at10 = IdAt(document, 10), at20 = IdAt(document, 20), at30 = IdAt(document, 30);

        CueCommands.NudgeCues(Ids(at10, at30), 2, document, new UndoManager());

        var byId = ActiveCues(document).ToDictionary(cue => cue.Id, cue => cue.Time);
        Assert.Equal(12, byId[at10], 3);
        Assert.Equal(32, byId[at30], 3);
        Assert.Equal(20, byId[at20], 3);
        Assert.Equal([12.0, 20.0, 32.0], ActiveCues(document).Select(cue => cue.Time));
    }

    [Fact]
    public void NudgeCues_IsOneUndoStep_RevertingAllSelected()
    {
        var document = WithCuesAt(5, 6, 7);
        var undo = new UndoManager();

        CueCommands.NudgeCues(AllIds(document), 1.0 / 30.0, document, undo);
        Assert.Equal([151.0, 181.0, 211.0], ActiveCues(document).Select(cue => Math.Round(cue.Time * 30)));

        undo.Undo();
        Assert.Equal([5.0, 6.0, 7.0], ActiveCues(document).Select(cue => cue.Time));
        undo.Redo();
        Assert.Equal([151.0, 181.0, 211.0], ActiveCues(document).Select(cue => Math.Round(cue.Time * 30)));
    }

    [Fact]
    public void NudgeCues_ClampsAtZero()
    {
        var document = WithCuesAt(0.01);
        CueCommands.NudgeCues(AllIds(document), -5, document, new UndoManager());
        Assert.Equal(0, ActiveCues(document)[0].Time, 4);
    }

    [Fact]
    public void NudgeCues_EmptySet_IsNoOp()
    {
        var document = WithCuesAt(9);
        var undo = new UndoManager();
        CueCommands.NudgeCues(Ids(), 1, document, undo);
        Assert.Equal(9, ActiveCues(document)[0].Time);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SnapCues_MovesEverySelectedCueToTheTarget()
    {
        var document = WithCuesAt(1, 50);
        var undo = new UndoManager();

        CueCommands.SnapCues(AllIds(document), 12.5, document, undo);
        Assert.Equal([12.5, 12.5], ActiveCues(document).Select(cue => cue.Time));

        undo.Undo();
        Assert.Equal([1.0, 50.0], ActiveCues(document).Select(cue => cue.Time));
    }

    // MARK: - duplicateAtPlayhead (CueCommandsDuplicateTests)

    [Fact]
    public void DuplicateAtPlayhead_InheritsAllPropertiesExceptIdTimeCueNumber()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(12.0, document, undo);
        var sourceId = ActiveCues(document)[0].Id;
        CueCommands.Rename(sourceId, "GO Wash", document, undo);
        CueCommands.SetNotes(sourceId, "clear out", document, undo);
        CueCommands.SetFadeTime(sourceId, new FadeTime { FadeIn = 2.0, FadeOut = 0.5 }, document, undo);
        var source = ActiveCues(document).Single(cue => cue.Id == sourceId);

        CueCommands.DuplicateAtPlayhead(sourceId, 30.0, document, undo);

        Assert.Equal(2, ActiveCues(document).Count);
        var duplicate = ActiveCues(document).Single(cue => cue.Id != sourceId);
        Assert.Equal(source.TypeId, duplicate.TypeId);
        Assert.Equal(source.Name, duplicate.Name);
        Assert.Equal(source.Notes, duplicate.Notes);
        Assert.True(duplicate.FadeTime.ValueEquals(source.FadeTime));
        Assert.NotSame(source.FadeTime, duplicate.FadeTime);
        Assert.Equal(30.0, duplicate.Time, 3);
        Assert.NotEqual(source.Id, duplicate.Id);
        Assert.Null(duplicate.CueNumber);
    }

    [Fact]
    public void DuplicateAtPlayhead_SourceCueIsNumbered_DuplicateIsStillNull()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var sourceId = ActiveCues(document)[0].Id;
        CueCommands.SetCueNumber(sourceId, 1.0, document, undo);

        CueCommands.DuplicateAtPlayhead(sourceId, 20.0, document, undo);

        Assert.Equal(1.0, ActiveCues(document).Single(cue => cue.Id == sourceId).CueNumber);
        Assert.Null(ActiveCues(document).Single(cue => cue.Id != sourceId).CueNumber);
    }

    [Fact]
    public void DuplicateAtPlayhead_UndoRemovesDuplicate_RedoRestores()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var sourceId = ActiveCues(document)[0].Id;

        CueCommands.DuplicateAtPlayhead(sourceId, 20.0, document, undo);
        Assert.Equal(2, ActiveCues(document).Count);

        undo.Undo();
        Assert.Single(ActiveCues(document));

        undo.Redo();
        Assert.Equal(2, ActiveCues(document).Count);
    }

    [Fact]
    public void DuplicateAtPlayhead_UnknownCueId_IsSilentNoOp()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(5.0, document, undo);

        CueCommands.DuplicateAtPlayhead(Guid.NewGuid(), 20.0, document, undo);

        Assert.Single(ActiveCues(document));
    }

    // MARK: - renumberSelected (CueCommandsRenumberTests, #535 / #830)

    [Fact]
    public void RenumberSelected_AssignsSequentialByTime_LeavingTimesUnchanged()
    {
        var document = WithCuesAt(2, 5, 9);

        CueCommands.RenumberSelected(AllIds(document), 10, 1, document, new UndoManager());

        Assert.Equal(10, NumberAt(document, 2)!.Value, 3);
        Assert.Equal(11, NumberAt(document, 5)!.Value, 3);
        Assert.Equal(12, NumberAt(document, 9)!.Value, 3);
        Assert.Equal([2.0, 5.0, 9.0], ActiveCues(document).Select(cue => cue.Time));
    }

    [Fact]
    public void RenumberSelected_LeavesUnselectedCuesUntouched()
    {
        var document = WithCuesAt(2, 5, 9);
        var undo = new UndoManager();
        CueCommands.SetCueNumber(IdAt(document, 5), 99, document, undo);

        CueCommands.RenumberSelected(Ids(IdAt(document, 2), IdAt(document, 9)), 1, 1, document, undo);

        Assert.Equal(1, NumberAt(document, 2)!.Value, 3);
        Assert.Equal(2, NumberAt(document, 9)!.Value, 3);
        Assert.Equal(99, NumberAt(document, 5)!.Value, 3);
    }

    [Fact]
    public void RenumberSelected_RespectsInterval()
    {
        var document = WithCuesAt(1, 2);

        CueCommands.RenumberSelected(AllIds(document), 5, 5, document, new UndoManager());

        Assert.Equal(5, NumberAt(document, 1)!.Value, 3);
        Assert.Equal(10, NumberAt(document, 2)!.Value, 3);
    }

    [Fact]
    public void RenumberSelected_RoundsToThreeDecimals()
    {
        var document = WithCuesAt(1, 2, 3, 4);

        CueCommands.RenumberSelected(AllIds(document), 1, 0.1, document, null);

        Assert.Equal([1.0, 1.1, 1.2, 1.3], ActiveCues(document).Select(cue => cue.CueNumber!.Value));
    }

    [Fact]
    public void RenumberSelected_IsOneUndoStep()
    {
        var document = WithCuesAt(1, 2);
        var undo = new UndoManager();

        CueCommands.RenumberSelected(AllIds(document), 3, 1, document, undo);
        Assert.Equal([3.0, 4.0], ActiveCues(document).Where(cue => cue.CueNumber.HasValue).Select(cue => cue.CueNumber!.Value));

        undo.Undo();
        Assert.All(ActiveCues(document), cue => Assert.Null(cue.CueNumber));
    }

    [Fact]
    public void RenumberSelected_EmptySet_IsNoOp()
    {
        var document = WithCuesAt(9);
        CueCommands.RenumberSelected(Ids(), 1, 1, document, new UndoManager());
        Assert.Null(ActiveCues(document)[0].CueNumber);
    }

    [Theory]
    [InlineData(-1.5, 1.0)]
    [InlineData(0, 1.0)]
    [InlineData(9999.5, 1.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(1.0, double.PositiveInfinity)]
    public void RenumberSelected_RejectsRunsOutsideTheDomain(double start, double interval)
    {
        var document = WithCuesAt(1, 2);
        var undo = new UndoManager();

        CueCommands.RenumberSelected(AllIds(document), start, interval, document, undo);

        Assert.All(ActiveCues(document), cue => Assert.Null(cue.CueNumber));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RenumberSelected_AcceptsTheDomainBounds()
    {
        var document = WithCuesAt(1);

        CueCommands.RenumberSelected(AllIds(document), CueNumberDomain.Minimum, 1, document, null);
        Assert.Equal(CueNumberDomain.Minimum, NumberAt(document, 1)!.Value, 4);

        CueCommands.RenumberSelected(AllIds(document), CueNumberDomain.Maximum, 1, document, null);
        Assert.Equal(CueNumberDomain.Maximum, NumberAt(document, 1)!.Value, 4);
    }

    // MARK: - setTypeForSelected (#752)

    private static readonly Guid TypeA = Guid.NewGuid();
    private static readonly Guid TypeB = Guid.NewGuid();

    private static CueListDocument TypedDocument()
    {
        var document = CueListDocument.CreateNew();
        document.Model.CuePointTypes = [Type("Alpha", "#4ECDC4", id: TypeA), Type("Beta", "#FFD93D", id: TypeB)];
        var item = Item(duration: 120, cues:
        [
            Cue(1, TypeA, name: "one", fade: FadeTime.Symmetric(1)),
            Cue(2, TypeA, name: "two", fade: FadeTime.Symmetric(2)),
            Cue(3, TypeB, name: "three", fade: FadeTime.Symmetric(3))
        ]);
        document.Model.Items = [item];
        document.Model.ActiveItemId = item.Id;
        return document;
    }

    [Fact]
    public void SetTypeForSelected_ChangesAllSelected()
    {
        var document = TypedDocument();
        CueCommands.SetTypeForSelected(AllIds(document), TypeB, document, new UndoManager());
        Assert.All(ActiveCues(document), cue => Assert.Equal(TypeB, cue.TypeId));
    }

    [Fact]
    public void SetTypeForSelected_LeavesUnselectedCuesUntouched()
    {
        var document = TypedDocument();
        var firstId = ActiveCues(document)[0].Id;
        var originalTypes = ActiveCues(document).ToDictionary(cue => cue.Id, cue => cue.TypeId);

        CueCommands.SetTypeForSelected(Ids(firstId), TypeB, document, new UndoManager());

        foreach (var cue in ActiveCues(document))
        {
            Assert.Equal(cue.Id == firstId ? TypeB : originalTypes[cue.Id], cue.TypeId);
        }
    }

    [Fact]
    public void SetTypeForSelected_IsOneUndoStep()
    {
        var document = TypedDocument();
        var undo = new UndoManager();

        CueCommands.SetTypeForSelected(AllIds(document), TypeB, document, undo);
        undo.Undo();

        Assert.Equal([TypeA, TypeA, TypeB], ActiveCues(document).Select(cue => cue.TypeId));
    }

    [Fact]
    public void SetTypeForSelected_PreservesTimeNameAndFade()
    {
        var document = TypedDocument();
        var before = ActiveCues(document).DeepClone();

        CueCommands.SetTypeForSelected(AllIds(document), TypeB, document, new UndoManager());

        var after = ActiveCues(document);
        Assert.Equal(before.Select(cue => cue.Time), after.Select(cue => cue.Time));
        Assert.Equal(before.Select(cue => cue.Name), after.Select(cue => cue.Name));
        Assert.Equal(before.Select(cue => cue.FadeTime.FadeIn), after.Select(cue => cue.FadeTime.FadeIn));
    }

    [Fact]
    public void SetTypeForSelected_EmptySet_IsNoOp()
    {
        var document = TypedDocument();
        CueCommands.SetTypeForSelected(Ids(), TypeB, document, new UndoManager());
        Assert.Equal([TypeA, TypeA, TypeB], ActiveCues(document).Select(cue => cue.TypeId));
    }

    // MARK: - autoFillCueNumbers (#763)

    private static MediaItem NumberedItem(params double?[] numbers) =>
        Item(name: "x.wav", cues: numbers.Select((number, index) => Cue(index, number: number, name: $"c{index}")));

    private static double? NumberOf(CueListDocument document, Guid itemId, Guid cueId) =>
        document.Model.Items.First(item => item.Id == itemId).Cues.First(cue => cue.Id == cueId).CueNumber;

    [Fact]
    public void AutoFill_WritesNumbersBack()
    {
        var media = NumberedItem(1, null, 3);
        var document = DocumentWith(media);
        CueCommands.AutoFillCueNumbers(media.Id, document, null);
        Assert.Equal(2, NumberOf(document, media.Id, media.Cues[1].Id));
    }

    [Fact]
    public void AutoFill_PreservesExistingNumbers()
    {
        var media = NumberedItem(1, null, 3);
        var cueIds = media.Cues.Select(cue => cue.Id).ToList();
        var document = DocumentWith(media);
        CueCommands.AutoFillCueNumbers(media.Id, document, null);
        Assert.Equal(1, NumberOf(document, media.Id, cueIds[0]));
        Assert.Equal(3, NumberOf(document, media.Id, cueIds[2]));
    }

    [Fact]
    public void AutoFill_UndoRestoresNull_RedoRefills()
    {
        var undo = new UndoManager();
        var media = NumberedItem(1, null, 3);
        var gapId = media.Cues[1].Id;
        var document = DocumentWith(media);

        CueCommands.AutoFillCueNumbers(media.Id, document, undo);
        Assert.Equal(2, NumberOf(document, media.Id, gapId));
        Assert.Equal("Auto-number Cues", undo.UndoActionName);

        undo.Undo();
        Assert.Null(NumberOf(document, media.Id, gapId));

        undo.Redo();
        Assert.Equal(2, NumberOf(document, media.Id, gapId));
    }

    [Fact]
    public void AutoFill_AllNumbered_IsNoOp_NoUndoStep()
    {
        var undo = new UndoManager();
        var media = NumberedItem(1, 2, 3);
        CueCommands.AutoFillCueNumbers(media.Id, DocumentWith(media), undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void AutoFill_TargetsGivenItem_NotActive()
    {
        var active = NumberedItem(1, 2);
        var target = NumberedItem(null, 5);
        var document = DocumentWith(active, target);

        CueCommands.AutoFillCueNumbers(target.Id, document, null);

        Assert.Equal(1, NumberOf(document, target.Id, target.Cues[0].Id));
        Assert.Equal(1, NumberOf(document, active.Id, active.Cues[0].Id));
        Assert.Equal(2, NumberOf(document, active.Id, active.Cues[1].Id));
    }

    // MARK: - snap to grid (CueCommandsGridTests)

    private static CueListDocument GridDocument(bool addBpmAnchorCue = true)
    {
        var document = CueListDocument.CreateNew();
        var typeId = Guid.NewGuid();
        document.Model.CuePointTypes = [Type("G", "#fff", id: typeId)];
        var cues = addBpmAnchorCue ? new[] { Cue(0, typeId, name: "anchor", bpm: 120, beatsPerBar: 4) } : [];
        var item = Item(name: "song.wav", duration: 10, cues: cues);
        document.Model.Items = [item];
        document.Model.ActiveItemId = item.Id;
        return document;
    }

    private static DerivedTempoGrid Grid(CueListDocument document) => DerivedTempoGrid.From(document.Model.ActiveItem!.Cues);

    private static HashSet<Guid> NonAnchor(CueListDocument document) =>
        [.. ActiveCues(document).Where(cue => cue.Bpm is null).Select(cue => cue.Id)];

    [Fact]
    public void SnapCuesToBeat_MovesEverySelectedNonAnchorCueToNearestBeat_InOneUndoStep()
    {
        var document = GridDocument();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(0.7, document, undo);
        CueCommands.AddCueAtPlayhead(2.1, document, undo);
        CueCommands.AddCueAtPlayhead(3.0, document, undo);

        CueCommands.SnapCuesToBeat(NonAnchor(document), Grid(document), 10, document, undo);

        Assert.Equal([0.5, 2.0, 3.0], ActiveCues(document).Where(cue => cue.Bpm is null).Select(cue => cue.Time));
        Assert.Equal("Snap Cues to Beat", undo.UndoActionName);
        undo.Undo();
        Assert.Equal([0.7, 2.1, 3.0], ActiveCues(document).Where(cue => cue.Bpm is null).Select(cue => cue.Time));
    }

    [Fact]
    public void SnapCuesToBar_MovesEverySelectedCueToNearestDownbeat()
    {
        var document = GridDocument();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(0.7, document, undo);
        CueCommands.AddCueAtPlayhead(2.1, document, undo);
        CueCommands.AddCueAtPlayhead(3.0, document, undo);

        CueCommands.SnapCuesToBar(NonAnchor(document), Grid(document), 10, document, undo);

        Assert.Equal([0.0, 2.0, 4.0], ActiveCues(document).Where(cue => cue.Bpm is null).Select(cue => cue.Time));
        Assert.Equal("Snap Cues to Bar", undo.UndoActionName);
    }

    [Fact]
    public void SnapCues_WithGridResolution_DispatchesToBeatOrBar()
    {
        var document = GridDocument();
        CueCommands.AddCueAtPlayhead(2.9, document, null);

        CueCommands.SnapCues(NonAnchor(document), Grid(document), GridResolution.Bar, 10, document, null);

        Assert.Equal(2.0, ActiveCues(document).Single(cue => cue.Bpm is null).Time);
    }

    [Fact]
    public void SnapCuesToGrid_EmptyGrid_IsNoOp()
    {
        var document = GridDocument(addBpmAnchorCue: false);
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(0.7, document, undo);

        CueCommands.SnapCuesToBeat(AllIds(document), Grid(document), 10, document, undo);

        Assert.Equal([0.7], ActiveCues(document).Select(cue => cue.Time));
        Assert.Equal("Add Cue", undo.UndoActionName);
    }

    [Fact]
    public void SnapCuesToGrid_EmptySelection_IsNoOp()
    {
        var document = GridDocument();
        CueCommands.AddCueAtPlayhead(0.7, document, null);
        CueCommands.SnapCuesToBeat(Ids(), Grid(document), 10, document, null);
        Assert.Equal([0.7], ActiveCues(document).Where(cue => cue.Bpm is null).Select(cue => cue.Time));
    }
}
