using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>CueCommandsItemTests</c>, <c>CueCommandsRelinkTests</c>,
/// <c>CueCommandsAdvanceMediaTests</c> and <c>CueCommandsPlaybackModeTests</c>.
/// </summary>
public sealed class CueCommandsItemTests
{
    private static MediaItem Named(string name) => Item(name: name, duration: 30);

    [Fact]
    public void AddItem_AppendsAndActivatesFirstItem()
    {
        var document = CueListDocument.CreateNew();
        var item = Named("a.wav");

        CueCommands.AddItem(item, document, null);

        Assert.Single(document.Model.Items);
        Assert.Equal(item.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void AddItem_DoesNotChangeActive_WhenAlreadySet()
    {
        var document = CueListDocument.CreateNew();
        var first = Named("a.wav");
        CueCommands.AddItem(first, document, null);

        CueCommands.AddItem(Named("b.wav"), document, null);

        Assert.Equal(2, document.Model.Items.Count);
        Assert.Equal(first.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void AddItems_GroupsAsSingleUndo()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        CueCommands.AddItems([Named("a"), Named("b"), Named("c")], document, undo);
        Assert.Equal(3, document.Model.Items.Count);
        Assert.Equal("Add Items", undo.UndoActionName);

        undo.Undo();
        Assert.Empty(document.Model.Items);
        Assert.Null(document.Model.ActiveItemId);
    }

    [Fact]
    public void AddItems_Empty_IsNoOp()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        CueCommands.AddItems([], document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RemoveItem_AdvancesActiveToNext()
    {
        var document = CueListDocument.CreateNew();
        MediaItem first = Named("a"), middle = Named("b"), last = Named("c");
        CueCommands.AddItems([first, middle, last], document, null);
        CueCommands.SetActiveItem(middle.Id, document);

        CueCommands.RemoveItem(middle.Id, document, null);

        Assert.Equal([first.Id, last.Id], document.Model.Items.Select(item => item.Id));
        Assert.Equal(last.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void RemoveItem_LastInList_AdvancesActiveToPrevious()
    {
        var document = CueListDocument.CreateNew();
        MediaItem first = Named("a"), last = Named("b");
        CueCommands.AddItems([first, last], document, null);
        CueCommands.SetActiveItem(last.Id, document);

        CueCommands.RemoveItem(last.Id, document, null);

        Assert.Equal(first.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void RemoveItem_OnlyItem_ClearsActive()
    {
        var document = CueListDocument.CreateNew();
        var only = Named("a");
        CueCommands.AddItem(only, document, null);

        CueCommands.RemoveItem(only.Id, document, null);

        Assert.Null(document.Model.ActiveItemId);
        Assert.Empty(document.Model.Items);
    }

    [Fact]
    public void RemoveItem_InactiveItem_KeepsActive()
    {
        var document = CueListDocument.CreateNew();
        MediaItem first = Named("a"), last = Named("b");
        CueCommands.AddItems([first, last], document, null);

        CueCommands.RemoveItem(last.Id, document, null);

        Assert.Equal(first.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void RemoveItem_UndoRestoresItemAndPriorActive()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        MediaItem first = Named("a"), last = Named("b");
        CueCommands.AddItems([first, last], document, undo);
        CueCommands.SetActiveItem(last.Id, document);

        CueCommands.RemoveItem(last.Id, document, undo);
        undo.Undo();

        Assert.Equal([first.Id, last.Id], document.Model.Items.Select(item => item.Id));
        Assert.Equal(last.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public void RenameItem_UpdatesDisplayName_UndoRestores()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var item = Named("a.wav");
        CueCommands.AddItem(item, document, undo);

        CueCommands.RenameItem(item.Id, "Act 1", document, undo);
        Assert.Equal("Act 1", document.Model.Items[0].Media.DisplayName);

        undo.Undo();
        Assert.Equal("a.wav", document.Model.Items[0].Media.DisplayName);
    }

    [Fact]
    public void ReorderItems_MovesWithinArray_PreservesActiveIdentity()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        MediaItem first = Named("a"), middle = Named("b"), last = Named("c");
        CueCommands.AddItems([first, middle, last], document, undo);
        CueCommands.SetActiveItem(middle.Id, document);

        CueCommands.ReorderItems([2], 0, document, undo);
        Assert.Equal([last.Id, first.Id, middle.Id], document.Model.Items.Select(item => item.Id));
        Assert.Equal(middle.Id, document.Model.ActiveItemId);

        undo.Undo();
        Assert.Equal([first.Id, middle.Id, last.Id], document.Model.Items.Select(item => item.Id));
    }

    [Theory]
    // Foundation's `move(fromOffsets:toOffset:)` semantics: the destination is
    // an offset in the array *before* the move.
    [InlineData(new[] { 0 }, 3, "bca")]
    [InlineData(new[] { 0 }, 2, "bac")]
    [InlineData(new[] { 0, 2 }, 1, "acb")]
    [InlineData(new[] { 1, 2 }, 0, "bca")]
    [InlineData(new[] { 2 }, 1, "acb")]
    public void ReorderItems_FollowsFoundationMoveSemantics(int[] source, int destination, string expected)
    {
        var document = CueListDocument.CreateNew();
        CueCommands.AddItems([Named("a"), Named("b"), Named("c")], document, null);

        CueCommands.ReorderItems(source, destination, document, null);

        Assert.Equal(expected, string.Concat(document.Model.Items.Select(item => item.Media.DisplayName)));
    }

    [Fact]
    public void ReorderItems_ThatChangesNothing_RegistersNoUndo()
    {
        var document = CueListDocument.CreateNew();
        CueCommands.AddItems([Named("a"), Named("b")], document, null);
        var undo = new UndoManager();

        CueCommands.ReorderItems([0], 0, document, undo);
        CueCommands.ReorderItems([0], 1, document, undo);

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetActiveItem_IsNotUndoable()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        MediaItem first = Named("a"), last = Named("b");
        CueCommands.AddItems([first, last], document, undo);
        undo.RemoveAllActions();

        CueCommands.SetActiveItem(last.Id, document);

        Assert.Equal(last.Id, document.Model.ActiveItemId);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void CueMutations_ScopedToActiveItem()
    {
        var document = CueListDocument.CreateNew();
        MediaItem first = Named("a"), second = Named("b");
        CueCommands.AddItems([first, second], document, null);

        CueCommands.SetActiveItem(first.Id, document);
        CueCommands.AddCueAtPlayhead(1.0, document, null);
        CueCommands.SetActiveItem(second.Id, document);
        CueCommands.AddCueAtPlayhead(2.0, document, null);

        Assert.Equal(1.0, Assert.Single(document.Model.Items.First(item => item.Id == first.Id).Cues).Time, 3);
        Assert.Equal(2.0, Assert.Single(document.Model.Items.First(item => item.Id == second.Id).Cues).Time, 3);
    }

    [Fact]
    public void RefreshBookmark_ReplacesBookmark_WithoutUndo()
    {
        var item = Named("a");
        var document = DocumentWith(item);
        var undo = new UndoManager();

        CueCommands.RefreshBookmark(item.Id, [9, 9], document);

        Assert.Equal([9, 9], document.Model.Items[0].Media.BookmarkData);
        Assert.False(undo.CanUndo);
    }

    // MARK: - relinkMedia (#577)

    [Fact]
    public void Relink_RepointsExistingItem_PreservingIdAndCues()
    {
        var cue = Cue(5, number: 1, name: "Hit");
        var item = Item(name: "old.wav", cues: [cue]);
        item.StartTimecodeFrames = 600;
        item.LtcMuted = true;
        item.AlternateName = "Intro";
        var document = DocumentWith(item);
        var newMedia = new MediaReference { DisplayName = "new.wav", Kind = MediaKind.Audio, Duration = 90, BookmarkData = [0x01, 0x02] };

        CueCommands.RelinkMedia(item.Id, newMedia, document, null);

        var relinked = Assert.Single(document.Model.Items);
        Assert.Equal(item.Id, relinked.Id);
        Assert.Equal([cue.Id], relinked.Cues.Select(c => c.Id));
        Assert.True(relinked.Media.ValueEquals(newMedia));
        Assert.Equal(600, relinked.StartTimecodeFrames);
        Assert.True(relinked.LtcMuted);
        Assert.Equal("Intro", relinked.AlternateName);
    }

    [Fact]
    public void Relink_IsUndoable()
    {
        var item = Item(name: "old.wav");
        var oldMedia = item.Media.DeepClone();
        var document = DocumentWith(item);
        var undo = new UndoManager();
        var newMedia = new MediaReference { DisplayName = "new.mov", Kind = MediaKind.Video, Duration = 90, BookmarkData = [0x09] };

        CueCommands.RelinkMedia(item.Id, newMedia, document, undo);
        Assert.True(document.Model.Items[0].Media.ValueEquals(newMedia));

        undo.Undo();
        Assert.True(document.Model.Items[0].Media.ValueEquals(oldMedia));
    }

    [Fact]
    public void Relink_UnknownId_IsNoOp()
    {
        var item = Item(name: "old.wav");
        var document = DocumentWith(item);

        CueCommands.RelinkMedia(Guid.NewGuid(), new MediaReference { DisplayName = "new.wav" }, document, null);

        Assert.Single(document.Model.Items);
        Assert.Equal("old.wav", document.Model.Items[0].Media.DisplayName);
    }

    // MARK: - Bundle paths recorded by an export (#907)

    [Fact]
    public void UndoAndRedo_KeepBundlePathsRecordedSince()
    {
        // Undo would not move the exported files back, so it keeps their paths.
        var item = Item(name: "a.wav");
        var document = DocumentWith(item);
        var undo = new UndoManager();
        CueCommands.RenameItem(item.Id, "b.wav", document, undo);
        CueCommands.RecordBundlePaths(new Dictionary<Guid, string> { [item.Id] = "media/b.wav" }, document);

        undo.Undo();
        Assert.Equal("a.wav", document.Model.Items[0].Media.DisplayName);
        Assert.Equal("media/b.wav", document.Model.Items[0].Media.BundlePath);

        undo.Redo();
        Assert.Equal("b.wav", document.Model.Items[0].Media.DisplayName);
        Assert.Equal("media/b.wav", document.Model.Items[0].Media.BundlePath);
    }

    [Fact]
    public void UndoAndRedoDeleteType_KeepBundlePathsRecordedSince()
    {
        // Deleting a type and importing a cue list restore whole items as well.
        var item = Item(name: "a.wav");
        var document = DocumentWith(item);
        var kept = new CuePointType { Id = Guid.NewGuid(), Name = "Kept", ColorHex = "#FFA94D" };
        var deleted = new CuePointType { Id = Guid.NewGuid(), Name = "Deleted", ColorHex = "#4ECDC4" };
        document.Model.CuePointTypes = [kept, deleted];
        var undo = new UndoManager();
        CueCommands.RemoveCuePointType(deleted.Id, kept.Id, document, undo);
        CueCommands.RecordBundlePaths(new Dictionary<Guid, string> { [item.Id] = "media/a.wav" }, document);

        undo.Undo();
        Assert.Equal(2, document.Model.CuePointTypes.Count);
        Assert.Equal("media/a.wav", document.Model.Items[0].Media.BundlePath);

        undo.Redo();
        Assert.Single(document.Model.CuePointTypes);
        Assert.Equal("media/a.wav", document.Model.Items[0].Media.BundlePath);
    }

    [Fact]
    public void UndoRelink_RestoresOnlyTheRelinkedItemsBundlePath()
    {
        // The recorded path belongs to the new file, not to the one undo returns to.
        var relinked = Item(name: "old.wav");
        relinked.Media.BundlePath = "media/old.wav";
        var other = Item(name: "other.wav");
        var document = DocumentWith(relinked, other);
        var undo = new UndoManager();
        CueCommands.RelinkMedia(relinked.Id, new MediaReference { DisplayName = "new.wav" }, document, undo);
        CueCommands.RecordBundlePaths(
            new Dictionary<Guid, string> { [relinked.Id] = "media/new.wav", [other.Id] = "media/other.wav" }, document);

        undo.Undo();
        Assert.Equal(["media/old.wav", "media/other.wav"], document.Model.Items.Select(item => item.Media.BundlePath!));

        undo.Redo();
        Assert.Equal(["media/new.wav", "media/other.wav"], document.Model.Items.Select(item => item.Media.BundlePath!));
    }

    // MARK: - next / previous / canStepSong / stepMediaAndPlay (#753)

    private static MediaItem Clip(string name) => Item(name: name, duration: 1, bookmark: [0x01]);

    private static CueListDocument Seed(MediaItem[] items, Guid? active)
    {
        var document = CueListDocument.CreateNew();
        document.Model.Items = [.. items];
        document.Model.ActiveItemId = active;
        return document;
    }

    [Fact]
    public void NextMediaItemId_ReturnsNextWhenMiddle()
    {
        MediaItem a = Clip("a"), b = Clip("b"), c = Clip("c");
        Assert.Equal(b.Id, CueCommands.NextMediaItemId(a.Id, [a, b, c]));
    }

    [Fact]
    public void NextMediaItemId_ReturnsNullAtLastItem()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        Assert.Null(CueCommands.NextMediaItemId(b.Id, [a, b]));
    }

    [Fact]
    public void NextMediaItemId_ReturnsNullForSingleItem()
    {
        var a = Clip("a");
        Assert.Null(CueCommands.NextMediaItemId(a.Id, [a]));
    }

    [Fact]
    public void NextMediaItemId_ReturnsNullForUnknownId() =>
        Assert.Null(CueCommands.NextMediaItemId(Guid.NewGuid(), [Clip("a"), Clip("b")]));

    [Fact]
    public void NextMediaItemId_ReturnsNullForEmptyList() => Assert.Null(CueCommands.NextMediaItemId(Guid.NewGuid(), []));

    [Fact]
    public void PreviousMediaItemId_ReturnsPreviousWhenMiddle()
    {
        MediaItem a = Clip("a"), b = Clip("b"), c = Clip("c");
        Assert.Equal(a.Id, CueCommands.PreviousMediaItemId(b.Id, [a, b, c]));
    }

    [Fact]
    public void PreviousMediaItemId_ReturnsNullAtFirstItem()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        Assert.Null(CueCommands.PreviousMediaItemId(a.Id, [a, b]));
    }

    [Fact]
    public void PreviousMediaItemId_ReturnsNullForSingleItem()
    {
        var a = Clip("a");
        Assert.Null(CueCommands.PreviousMediaItemId(a.Id, [a]));
    }

    [Fact]
    public void PreviousMediaItemId_ReturnsNullForUnknownId() =>
        Assert.Null(CueCommands.PreviousMediaItemId(Guid.NewGuid(), [Clip("a"), Clip("b")]));

    [Fact]
    public void PreviousMediaItemId_ReturnsNullForEmptyList() => Assert.Null(CueCommands.PreviousMediaItemId(Guid.NewGuid(), []));

    [Fact]
    public void CanStepSong_PrevFalseAtFirst_TrueInMiddle()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        Assert.False(CueCommands.CanStepSong(PlayheadStep.Previous, a.Id, [a, b]));
        Assert.True(CueCommands.CanStepSong(PlayheadStep.Previous, b.Id, [a, b]));
    }

    [Fact]
    public void CanStepSong_NextTrueInMiddle_FalseAtLast()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        Assert.True(CueCommands.CanStepSong(PlayheadStep.Next, a.Id, [a, b]));
        Assert.False(CueCommands.CanStepSong(PlayheadStep.Next, b.Id, [a, b]));
    }

    [Fact]
    public void CanStepSong_FalseForNullActive()
    {
        var a = Clip("a");
        Assert.False(CueCommands.CanStepSong(PlayheadStep.Previous, null, [a]));
        Assert.False(CueCommands.CanStepSong(PlayheadStep.Next, null, [a]));
    }

    [Fact]
    public async Task Advance_MovesActiveToNextAndInvokesPlay()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], a.Id);
        Guid? playedId = null;

        await CueCommands.AdvanceToNextMediaAndPlay(document, id => { playedId = id; return Task.CompletedTask; });

        Assert.Equal(b.Id, document.Model.ActiveItemId);
        Assert.Equal(b.Id, playedId);
    }

    [Fact]
    public async Task Advance_AtLastItem_IsNoOp()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], b.Id);
        var playCalled = false;

        await CueCommands.AdvanceToNextMediaAndPlay(document, _ => { playCalled = true; return Task.CompletedTask; });

        Assert.Equal(b.Id, document.Model.ActiveItemId);
        Assert.False(playCalled);
    }

    [Fact]
    public async Task Advance_CapturesNextIdAtFireTime()
    {
        MediaItem a = Clip("a"), b = Clip("b"), c = Clip("c");
        var document = Seed([a, b, c], a.Id);
        document.Model.Items = [a, c];

        await CueCommands.AdvanceToNextMediaAndPlay(document, _ => Task.CompletedTask);

        Assert.Equal(c.Id, document.Model.ActiveItemId);
    }

    [Fact]
    public async Task Advance_WithNullActive_IsNoOp()
    {
        var document = Seed([Clip("a")], null);
        var playCalled = false;

        await CueCommands.AdvanceToNextMediaAndPlay(document, _ => { playCalled = true; return Task.CompletedTask; });

        Assert.Null(document.Model.ActiveItemId);
        Assert.False(playCalled);
    }

    [Fact]
    public async Task StepPrevious_MovesActiveToPreviousAndInvokesPlay()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], b.Id);
        Guid? playedId = null;

        await CueCommands.StepMediaAndPlay(PlayheadStep.Previous, document, id => { playedId = id; return Task.CompletedTask; });

        Assert.Equal(a.Id, document.Model.ActiveItemId);
        Assert.Equal(a.Id, playedId);
    }

    [Fact]
    public async Task StepPrevious_AtFirstItem_IsNoOp()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], a.Id);
        var playCalled = false;

        await CueCommands.StepMediaAndPlay(PlayheadStep.Previous, document, _ => { playCalled = true; return Task.CompletedTask; });

        Assert.Equal(a.Id, document.Model.ActiveItemId);
        Assert.False(playCalled);
    }

    [Fact]
    public async Task StepPrevious_WithNullActive_IsNoOp()
    {
        var document = Seed([Clip("a")], null);
        var playCalled = false;

        await CueCommands.StepMediaAndPlay(PlayheadStep.Previous, document, _ => { playCalled = true; return Task.CompletedTask; });

        Assert.Null(document.Model.ActiveItemId);
        Assert.False(playCalled);
    }

    [Fact]
    public async Task StepNext_MovesActiveToNextAndInvokesPlay()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], a.Id);
        Guid? playedId = null;

        await CueCommands.StepMediaAndPlay(PlayheadStep.Next, document, id => { playedId = id; return Task.CompletedTask; });

        Assert.Equal(b.Id, document.Model.ActiveItemId);
        Assert.Equal(b.Id, playedId);
    }

    [Fact]
    public async Task StepNext_AtLastItem_IsNoOp()
    {
        MediaItem a = Clip("a"), b = Clip("b");
        var document = Seed([a, b], b.Id);
        var playCalled = false;

        await CueCommands.StepMediaAndPlay(PlayheadStep.Next, document, _ => { playCalled = true; return Task.CompletedTask; });

        Assert.Equal(b.Id, document.Model.ActiveItemId);
        Assert.False(playCalled);
    }

    // MARK: - setPlaybackMode

    [Fact]
    public void SetPlaybackMode_UpdatesModel()
    {
        var document = CueListDocument.CreateNew();
        Assert.Equal(PlaybackMode.PlayOnce, document.Model.PlaybackMode);

        CueCommands.SetPlaybackMode(PlaybackMode.Loop, document, null);

        Assert.Equal(PlaybackMode.Loop, document.Model.PlaybackMode);
    }

    [Fact]
    public void SetPlaybackMode_NoOpWhenAlreadyEqual()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        CueCommands.SetPlaybackMode(PlaybackMode.PlayOnce, document, undo);

        Assert.Equal(PlaybackMode.PlayOnce, document.Model.PlaybackMode);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetPlaybackMode_UndoRestoresPrevious()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        CueCommands.SetPlaybackMode(PlaybackMode.AutoNext, document, undo);
        Assert.Equal(PlaybackMode.AutoNext, document.Model.PlaybackMode);

        undo.Undo();
        Assert.Equal(PlaybackMode.PlayOnce, document.Model.PlaybackMode);

        undo.Redo();
        Assert.Equal(PlaybackMode.AutoNext, document.Model.PlaybackMode);
    }
}
