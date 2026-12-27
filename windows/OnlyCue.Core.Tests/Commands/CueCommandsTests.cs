using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>Mirrors <c>OnlyCueTests/CueCommandsTests.swift</c>: the cue mutations
/// scoped to the active item, each one undoable.</summary>
public sealed class CueCommandsTests
{
    private static Cue OnlyCue(CueListDocument document) => Assert.Single(ActiveCues(document));

    [Fact]
    public void AddCueAtPlayhead_AppendsCueAtGivenTime()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();

        CueCommands.AddCueAtPlayhead(5.25, document, undo);

        Assert.Equal(5.25, OnlyCue(document).Time, 3);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public void AddCueAtPlayhead_CreatesWithEmptyName()
    {
        var document = DocumentWithItem();
        CueCommands.AddCueAtPlayhead(1.0, document, new UndoManager());
        Assert.Equal("", OnlyCue(document).Name);
    }

    [Fact]
    public void AddCueAtPlayhead_ClampsNegativeTimeToZero()
    {
        var document = DocumentWithItem();
        CueCommands.AddCueAtPlayhead(-3, document, null);
        Assert.Equal(0, OnlyCue(document).Time);
    }

    [Fact]
    public void AddCueAtPlayhead_UndoEmptiesList_RedoRestoresCue()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();

        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var originalId = OnlyCue(document).Id;

        undo.Undo();
        Assert.Empty(ActiveCues(document));

        undo.Redo();
        Assert.Equal(originalId, OnlyCue(document).Id);
    }

    [Fact]
    public void AddCueAtPlayhead_NamesTheUndoStep()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        Assert.Equal("Add Cue", undo.UndoActionName);
    }

    [Fact]
    public void Delete_RemovesCue_UndoRestoresIt()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;

        CueCommands.Delete(new HashSet<Guid> { cueId }, document, undo);
        Assert.Empty(ActiveCues(document));

        undo.Undo();
        Assert.Equal(cueId, OnlyCue(document).Id);
        Assert.Equal(1.0, OnlyCue(document).Time, 3);
    }

    // Swift: CueCommandsDeleteTests.
    [Fact]
    public void Delete_RemovesOnlyTheGivenCues_InOneUndoStep()
    {
        var document = DocumentWithItem();
        foreach (var time in new[] { 1.0, 2.0, 3.0 })
        {
            CueCommands.AddCueAtPlayhead(time, document, null);
        }

        var before = ActiveCues(document).Select(cue => cue.Id).ToList();
        var undo = new UndoManager();
        CueCommands.Delete(new HashSet<Guid> { before[0], before[2] }, document, undo);
        Assert.Equal([before[1]], ActiveCues(document).Select(cue => cue.Id));

        undo.Undo();
        Assert.Equal(before, ActiveCues(document).Select(cue => cue.Id));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Delete_WithNothingToDelete_RegistersNoUndo()
    {
        var document = DocumentWithItem();
        CueCommands.AddCueAtPlayhead(1.0, document, null);
        var undo = new UndoManager();

        CueCommands.Delete(new HashSet<Guid>(), document, undo);
        CueCommands.Delete(new HashSet<Guid> { Guid.NewGuid() }, document, undo);

        Assert.Single(ActiveCues(document));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Rename_UpdatesName_UndoRestoresPriorName()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;
        var originalName = OnlyCue(document).Name;

        CueCommands.Rename(cueId, "Chorus", document, undo);
        Assert.Equal("Chorus", OnlyCue(document).Name);

        undo.Undo();
        Assert.Equal(originalName, OnlyCue(document).Name);
    }

    [Fact]
    public void Retime_PreservesCueNumberEvenWhenOrderingInverts()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var firstId = ActiveCues(document)[0].Id;
        var secondId = ActiveCues(document)[^1].Id;
        CueCommands.SetCueNumber(firstId, 1.0, document, undo);
        CueCommands.SetCueNumber(secondId, 2.0, document, undo);

        CueCommands.Retime(firstId, 9.0, document, undo);

        Assert.Equal(1.0, ActiveCues(document).Single(cue => cue.Id == firstId).CueNumber);
        Assert.Equal(2.0, ActiveCues(document).Single(cue => cue.Id == secondId).CueNumber);
        Assert.Equal([secondId, firstId], ActiveCues(document).Select(cue => cue.Id));
    }

    [Fact]
    public void NudgeCues_PreservesCueNumber()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(2.0, document, undo);
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var firstId = ActiveCues(document)[0].Id;
        CueCommands.SetCueNumber(firstId, 1.0, document, undo);

        CueCommands.NudgeCues(new HashSet<Guid> { firstId }, 10.0, document, undo);

        Assert.Equal(1.0, ActiveCues(document).Single(cue => cue.Id == firstId).CueNumber);
    }

    [Fact]
    public void SnapCues_PreservesCueNumber()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(2.0, document, undo);
        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        var firstId = ActiveCues(document)[0].Id;
        CueCommands.SetCueNumber(firstId, 1.0, document, undo);

        CueCommands.SnapCues(new HashSet<Guid> { firstId }, 12.0, document, undo);

        Assert.Equal(1.0, ActiveCues(document).Single(cue => cue.Id == firstId).CueNumber);
    }

    [Fact]
    public void Retime_UpdatesTime_UndoRestoresPriorTime()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;

        CueCommands.Retime(cueId, 7.5, document, undo);
        Assert.Equal(7.5, OnlyCue(document).Time, 3);

        undo.Undo();
        Assert.Equal(1.0, OnlyCue(document).Time, 3);
    }

    [Fact]
    public void AddMultiple_KeepsCuesSortedByTime()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();

        CueCommands.AddCueAtPlayhead(5.0, document, undo);
        CueCommands.AddCueAtPlayhead(2.0, document, undo);
        CueCommands.AddCueAtPlayhead(8.0, document, undo);

        Assert.Equal([2.0, 5.0, 8.0], ActiveCues(document).Select(cue => cue.Time));
    }

    [Fact]
    public void AddCueAtPlayhead_AssignsDefaultCuePointTypeId()
    {
        var document = DocumentWithItem();
        var defaultTypeId = document.Model.DefaultCuePointTypeId;

        CueCommands.AddCueAtPlayhead(5.0, document, new UndoManager());

        Assert.Equal(defaultTypeId, OnlyCue(document).TypeId);
    }

    [Fact]
    public void AddCueAtPlayhead_LeavesCueNumberNull()
    {
        var document = DocumentWithItem();
        CueCommands.AddCueAtPlayhead(5.0, document, new UndoManager());
        Assert.Null(OnlyCue(document).CueNumber);
    }

    [Fact]
    public void AddCueAtPlayhead_AmongExistingNumberedCues_StillLeavesNewCueNull()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        CueCommands.SetCueNumber(ActiveCues(document)[0].Id, 1.0, document, undo);

        CueCommands.AddCueAtPlayhead(5.0, document, undo);

        var cues = ActiveCues(document);
        Assert.Equal(2, cues.Count);
        Assert.Equal(1.0, cues[0].CueNumber);
        Assert.Null(cues[1].CueNumber);
    }

    [Fact]
    public void AddCueAtPlayhead_WithExplicitTypeId_AssignsThatTypeId_UndoRemoves()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        var lighting = Type("Lighting", "#FF6B6B", hotkey: 1);
        document.Model.CuePointTypes.Add(lighting);

        CueCommands.AddCueAtPlayhead(4.25, lighting.Id, document, undo);

        Assert.Equal(4.25, OnlyCue(document).Time, 3);
        Assert.Equal(lighting.Id, OnlyCue(document).TypeId);

        undo.Undo();
        Assert.Empty(ActiveCues(document));
    }

    [Fact]
    public void AddCueAtPlayhead_WithUnknownTypeId_IsNoOp()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();

        CueCommands.AddCueAtPlayhead(4.25, Guid.NewGuid(), document, undo);

        Assert.Empty(ActiveCues(document));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetType_UpdatesTypeId_UndoRestoresPriorTypeId()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        var originalTypeId = document.Model.DefaultCuePointTypeId;
        var newType = new CuePointType { Id = Guid.NewGuid(), Name = "Sound", ColorHex = "#FF6B6B", DefaultNamePattern = "Sound" };
        document.Model.CuePointTypes.Add(newType);
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;

        CueCommands.SetType(cueId, newType.Id, document, undo);
        Assert.Equal(newType.Id, OnlyCue(document).TypeId);

        undo.Undo();
        Assert.Equal(originalTypeId, OnlyCue(document).TypeId);
    }

    [Fact]
    public void SetCueNumber_UpdatesNumber_UndoRestoresPriorNumber()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;
        var originalNumber = OnlyCue(document).CueNumber;

        var result = CueCommands.SetCueNumber(cueId, 1.5, document, undo);
        Assert.Equal(Presentation.CueNumberValidationResult.Ok, result);
        Assert.Equal(1.5, OnlyCue(document).CueNumber!.Value, 4);

        undo.Undo();
        Assert.Equal(originalNumber, OnlyCue(document).CueNumber);
    }

    [Fact]
    public void SetCueNumber_RejectedByTheValidator_ReturnsTheResultAndDoesNotMutate()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        CueCommands.AddCueAtPlayhead(2.0, document, undo);
        CueCommands.SetCueNumber(ActiveCues(document)[0].Id, 1, document, undo);
        var stepsBefore = undo.UndoActionName;

        var duplicate = CueCommands.SetCueNumber(ActiveCues(document)[1].Id, 1, document, undo);
        var invalid = CueCommands.SetCueNumber(ActiveCues(document)[1].Id, 0, document, undo);

        Assert.Equal(Presentation.CueNumberValidationKind.Duplicate, duplicate.Kind);
        Assert.Equal(Presentation.CueNumberValidationKind.InvalidFormat, invalid.Kind);
        Assert.Null(ActiveCues(document)[1].CueNumber);
        Assert.Equal(stepsBefore, undo.UndoActionName);
    }

    [Fact]
    public void SetFadeTime_UpdatesFade_UndoRestoresPriorFade()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;
        var originalFade = OnlyCue(document).FadeTime.DeepCopy();

        var split = new FadeTime { FadeIn = 1.0, FadeOut = 2.0 };
        CueCommands.SetFadeTime(cueId, split, document, undo);
        Assert.True(OnlyCue(document).FadeTime.ValueEquals(split));

        undo.Undo();
        Assert.True(OnlyCue(document).FadeTime.ValueEquals(originalFade));
    }

    [Fact]
    public void SetFadeTime_DoesNotAliasTheCallersFade()
    {
        var document = DocumentWithItem();
        CueCommands.AddCueAtPlayhead(1.0, document, null);
        var fade = new FadeTime { FadeIn = 1.0, FadeOut = 2.0 };

        CueCommands.SetFadeTime(OnlyCue(document).Id, fade, document, null);
        fade.FadeIn = 9;

        Assert.Equal(1.0, OnlyCue(document).FadeTime.FadeIn);
    }

    [Fact]
    public void SetNotes_UpdatesNotes_UndoRestoresPriorNotes()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;
        var originalNotes = OnlyCue(document).Notes;

        CueCommands.SetNotes(cueId, "Wait for the breath", document, undo);
        Assert.Equal("Wait for the breath", OnlyCue(document).Notes);

        undo.Undo();
        Assert.Equal(originalNotes, OnlyCue(document).Notes);
    }

    [Fact]
    public void CueMutations_NoActiveItem_AreNoOps()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        CueCommands.AddCueAtPlayhead(5.0, document, undo);

        Assert.Empty(document.Model.Items);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void UndoThenRedo_RepeatedCycles_StayConsistent()
    {
        // The C# model is reference types: a snapshot that aliased the live
        // list would drift on the second cycle.
        var document = DocumentWithItem();
        var undo = new UndoManager();
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        var cueId = OnlyCue(document).Id;
        CueCommands.Rename(cueId, "A", document, undo);

        for (var cycle = 0; cycle < 3; cycle++)
        {
            undo.Undo();
            Assert.Equal("", OnlyCue(document).Name);
            undo.Redo();
            Assert.Equal("A", OnlyCue(document).Name);
        }
    }

    // MARK: - Change notification (C# only: Swift's @Published fires for free)

    [Fact]
    public void Mutation_UndoAndRedo_EachRaiseDocumentChanged()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        var changes = 0;
        document.Changed += (_, _) => changes++;

        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        Assert.Equal(1, changes);

        undo.Undo();
        Assert.Equal(2, changes);

        undo.Redo();
        Assert.Equal(3, changes);
    }

    [Fact]
    public void NoOp_DoesNotRaiseDocumentChanged()
    {
        var document = CueListDocument.CreateNew();
        var changes = 0;
        document.Changed += (_, _) => changes++;

        CueCommands.AddCueAtPlayhead(1.0, document, null);
        CueCommands.NudgeCues(new HashSet<Guid>(), 1, document, null);

        Assert.Equal(0, changes);
    }
}

internal static class FadeTimeTestExtensions
{
    public static FadeTime DeepCopy(this FadeTime fade) => new() { FadeIn = fade.FadeIn, FadeOut = fade.FadeOut };
}
