using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>CueCommandsLTCTests</c>, <c>CueCommandsMA2Tests</c>,
/// <c>CueCommandsSetMediaColorTests</c>, <c>CueCommandsTimecodeTests</c>,
/// <c>CueCommandsUpdateMediaItemTests</c> and <c>CueCommandsSetTempoTests</c>.
/// </summary>
public sealed class CueCommandsItemFieldTests
{
    private static CueListDocument Seed(params MediaItem[] items)
    {
        var document = CueListDocument.CreateNew();
        document.Model.Items = [.. items];
        return document;
    }

    // MARK: - LTC (#754 / #793)

    private static StripedTimecodeTrack Track(int channel) => new()
    {
        AnchorTimecode = Timecode.FromFrameCount(108_000, SmpteFramerate.Fps30),
        AnchorPlaybackSeconds = 0,
        LtcChannel = channel
    };

    [Fact]
    public void RememberLtc_WritesWhenNull()
    {
        var item = Item(name: "a.wav", duration: 10);
        var document = Seed(item);
        var remembered = Track(1);

        CueCommands.RememberLtc(remembered, item.Id, document);

        Assert.True(document.Model.Items[0].RememberedLtc.ValueEquals(remembered));
    }

    [Fact]
    public void RememberLtc_DoesNotOverwriteExisting()
    {
        var item = Item();
        item.RememberedLtc = Track(1);
        var document = Seed(item);

        CueCommands.RememberLtc(Track(2), item.Id, document);

        Assert.Equal(1, document.Model.Items[0].RememberedLtc?.LtcChannel);
    }

    [Fact]
    public void RememberLtc_IgnoresUnknownId()
    {
        var document = Seed(Item());
        CueCommands.RememberLtc(Track(1), Guid.NewGuid(), document);
        Assert.Null(document.Model.Items[0].RememberedLtc);
    }

    [Fact]
    public void ClearRememberedLtc_Nulls()
    {
        var item = Item();
        item.RememberedLtc = Track(1);
        var document = Seed(item);

        CueCommands.ClearRememberedLtc(item.Id, document);

        Assert.Null(document.Model.Items[0].RememberedLtc);
    }

    [Fact]
    public void RefineRememberedLtc_AfterClear_DoesNotResurrectTheValue()
    {
        var item = Item();
        var document = Seed(item);

        CueCommands.ClearRememberedLtc(item.Id, document);
        CueCommands.RefineRememberedLtc(Track(1), item.Id, document);

        Assert.Null(document.Model.Items[0].RememberedLtc);
    }

    [Fact]
    public void RefineRememberedLtc_OnTheSameChannel_ReplacesWithTheMeasuredBounds()
    {
        var item = Item();
        var document = Seed(item);
        CueCommands.RememberLtc(Track(1), item.Id, document);
        var refined = Track(1);
        refined.ValidFrom = 2;
        refined.ValidUntil = 50;

        CueCommands.RefineRememberedLtc(refined, item.Id, document);

        Assert.Equal(50, document.Model.Items[0].RememberedLtc?.ValidUntil);
    }

    [Fact]
    public void RefineRememberedLtc_OnADifferentChannel_IsIgnored()
    {
        var item = Item();
        var document = Seed(item);
        CueCommands.RememberLtc(Track(1), item.Id, document);

        CueCommands.RefineRememberedLtc(Track(0), item.Id, document);

        Assert.Equal(1, document.Model.Items[0].RememberedLtc?.LtcChannel);
    }

    [Fact]
    public void RememberLtc_IsNotUndoable()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();

        CueCommands.RememberLtc(Track(1), item.Id, document);
        CueCommands.ClearRememberedLtc(item.Id, document);

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetLtcChannelSelection_StoresTheChoice()
    {
        var item = Item();
        var document = Seed(item);
        CueCommands.SetLtcChannelSelection(LtcChannelSelection.Channel(1), item.Id, document, null);
        Assert.Equal(LtcChannelSelection.Channel(1), document.Model.Items[0].LtcChannelSelection);
    }

    [Fact]
    public void SetLtcChannelSelection_IsUndoable()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();

        CueCommands.SetLtcChannelSelection(LtcChannelSelection.Channel(1), item.Id, document, undo);
        Assert.Equal(LtcChannelSelection.Channel(1), document.Model.Items[0].LtcChannelSelection);
        Assert.Equal("Set LTC Channel", undo.UndoActionName);

        undo.Undo();
        Assert.Equal(LtcChannelSelection.Auto, document.Model.Items[0].LtcChannelSelection);
        undo.Redo();
        Assert.Equal(LtcChannelSelection.Channel(1), document.Model.Items[0].LtcChannelSelection);
    }

    [Fact]
    public void ClearRememberedLtc_LeavesTheChannelSelectionAlone()
    {
        var item = Item();
        var document = Seed(item);
        CueCommands.SetLtcChannelSelection(LtcChannelSelection.Channel(1), item.Id, document, null);
        CueCommands.RememberLtc(Track(1), item.Id, document);

        CueCommands.ClearRememberedLtc(item.Id, document);

        Assert.Null(document.Model.Items[0].RememberedLtc);
        Assert.Equal(LtcChannelSelection.Channel(1), document.Model.Items[0].LtcChannelSelection);
    }

    [Fact]
    public void SetLtcChannelSelection_UnchangedValue_DoesNotRegisterUndo()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();
        CueCommands.SetLtcChannelSelection(LtcChannelSelection.Auto, item.Id, document, undo);
        Assert.False(undo.CanUndo);
    }

    // MARK: - MA2 push target (#683)

    private static Ma2PushTarget Target() => new()
    {
        SequenceSlot = 18,
        TimecodeSlot = 3,
        ExecutorPage = 2,
        ExecutorNumber = 3,
        TimecodeCommand = Ma2TimecodeCommand.Goto,
        IncludedTypeIds = []
    };

    [Fact]
    public void SetMa2PushTarget_PersistsOnItem_OthersUntouched()
    {
        MediaItem a = Item(name: "a.wav"), b = Item(name: "b.wav");
        var document = DocumentWith(a, b);

        CueCommands.SetMa2PushTarget(Target(), a.Id, document, null);

        Assert.True(document.Model.Items.First(item => item.Id == a.Id).Ma2PushTarget.ValueEquals(Target()));
        Assert.Null(document.Model.Items.First(item => item.Id == b.Id).Ma2PushTarget);
    }

    [Fact]
    public void SetMa2PushTarget_UnknownItem_IsNoOp()
    {
        var document = DocumentWith(Item(name: "a.wav"));
        CueCommands.SetMa2PushTarget(Target(), Guid.NewGuid(), document, null);
        Assert.Null(document.Model.Items[0].Ma2PushTarget);
    }

    [Fact]
    public void SetMa2PushTarget_SameValue_RegistersNoUndo()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var undo = new UndoManager();

        CueCommands.SetMa2PushTarget(Target(), a.Id, document, undo);
        Assert.True(undo.CanUndo);
        undo.RemoveAllActions();

        CueCommands.SetMa2PushTarget(Target(), a.Id, document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetMa2PushTarget_Undo_RestoresPreviousValue()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var undo = new UndoManager();

        CueCommands.SetMa2PushTarget(Target(), a.Id, document, undo);
        var changed = Target();
        changed.SequenceSlot = 99;
        CueCommands.SetMa2PushTarget(changed, a.Id, document, undo);

        undo.Undo();
        Assert.True(document.Model.Items[0].Ma2PushTarget.ValueEquals(Target()));
        undo.Undo();
        Assert.Null(document.Model.Items[0].Ma2PushTarget);
    }

    [Fact]
    public void SetMa2PushTarget_DoesNotAliasTheCallersTarget()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var target = Target();

        CueCommands.SetMa2PushTarget(target, a.Id, document, null);
        target.SequenceSlot = 1;

        Assert.Equal(18, document.Model.Items[0].Ma2PushTarget?.SequenceSlot);
    }

    // MARK: - setMediaColor (#782)

    private static readonly string Green = CuePointTypePalette.DefaultPalette[3];
    private static readonly string Blue = CuePointTypePalette.DefaultPalette[5];

    private static CueListDocument Clips(int count)
    {
        var document = CueListDocument.CreateNew();
        document.Model.Items = Enumerable.Range(0, count).Select(index => Item(name: $"clip-{index}.wav", duration: 10, bookmark: [])).ToList();
        document.Model.ActiveItemId = document.Model.Items.FirstOrDefault()?.Id;
        return document;
    }

    [Fact]
    public void SetMediaColor_SetsColorOnTargetItem()
    {
        var document = Clips(1);
        CueCommands.SetMediaColor(document.Model.Items[0].Id, Green, document, null);
        Assert.Equal(Green, document.Model.Items[0].ColorHex);
    }

    [Fact]
    public void SetMediaColor_LeavesOtherItemsUntouched()
    {
        var document = Clips(3);
        CueCommands.SetMediaColor(document.Model.Items[1].Id, Green, document, null);
        Assert.Null(document.Model.Items[0].ColorHex);
        Assert.Equal(Green, document.Model.Items[1].ColorHex);
        Assert.Null(document.Model.Items[2].ColorHex);
    }

    [Fact]
    public void SetMediaColor_IsASingleUndoStep_AndUndoRestoresPreviousValue()
    {
        var document = Clips(1);
        var id = document.Model.Items[0].Id;
        var undo = new UndoManager();

        CueCommands.SetMediaColor(id, Green, document, undo);
        CueCommands.SetMediaColor(id, Blue, document, undo);
        Assert.Equal(Blue, document.Model.Items[0].ColorHex);
        Assert.Equal("Set Color", undo.UndoActionName);

        undo.Undo();
        Assert.Equal(Green, document.Model.Items[0].ColorHex);
        undo.Undo();
        Assert.Null(document.Model.Items[0].ColorHex);

        undo.Redo();
        Assert.Equal(Green, document.Model.Items[0].ColorHex);
    }

    [Fact]
    public void SetMediaColor_NullClearsAnExistingColor()
    {
        var document = Clips(1);
        var id = document.Model.Items[0].Id;
        var undo = new UndoManager();

        CueCommands.SetMediaColor(id, Green, document, undo);
        CueCommands.SetMediaColor(id, null, document, undo);

        Assert.Null(document.Model.Items[0].ColorHex);
        Assert.Equal("Clear Color", undo.UndoActionName);
        undo.Undo();
        Assert.Equal(Green, document.Model.Items[0].ColorHex);
    }

    [Fact]
    public void SetMediaColor_UnknownItemId_IsANoOp()
    {
        var document = Clips(1);
        var undo = new UndoManager();
        CueCommands.SetMediaColor(Guid.NewGuid(), Green, document, undo);
        Assert.Null(document.Model.Items[0].ColorHex);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetMediaColor_SettingTheCurrentColor_RegistersNoUndo()
    {
        var document = Clips(1);
        var id = document.Model.Items[0].Id;
        CueCommands.SetMediaColor(id, Green, document, null);
        var undo = new UndoManager();

        CueCommands.SetMediaColor(id, Green, document, undo);

        Assert.Equal(Green, document.Model.Items[0].ColorHex);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetMediaColor_NonPaletteHex_IsRejected()
    {
        var document = Clips(1);
        var undo = new UndoManager();
        CueCommands.SetMediaColor(document.Model.Items[0].Id, "#123456", document, undo);
        Assert.Null(document.Model.Items[0].ColorHex);
        Assert.False(undo.CanUndo);
    }

    // MARK: - timecode (CueCommandsTimecodeTests)

    [Fact]
    public void SetProjectTimecodeSettings_ChangesModel_AndUndoRestores()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        Assert.Equal(SmpteFramerate.Fps30, document.Model.TimecodeSettings.Framerate);

        CueCommands.SetProjectTimecodeSettings(new ProjectTimecodeSettings { Framerate = SmpteFramerate.Fps25 }, document, undo);
        Assert.Equal(SmpteFramerate.Fps25, document.Model.TimecodeSettings.Framerate);

        undo.Undo();
        Assert.Equal(SmpteFramerate.Fps30, document.Model.TimecodeSettings.Framerate);
        undo.Redo();
        Assert.Equal(SmpteFramerate.Fps25, document.Model.TimecodeSettings.Framerate);
    }

    [Fact]
    public void RateChange_KeepsStartTimecodes_AndOneUndoRestoresBoth()
    {
        var document = Clips(3);
        int[] starts = [108_000, 1_799, 0];
        for (var i = 0; i < starts.Length; i++)
        {
            document.Model.Items[i].StartTimecodeFrames = starts[i];
        }

        var undo = new UndoManager();
        CueCommands.SetProjectTimecodeSettings(new ProjectTimecodeSettings { Framerate = SmpteFramerate.Fps25 }, document, undo);
        Assert.Equal([90_000, 1_499, 0], document.Model.Items.Select(item => item.StartTimecodeFrames));

        // Undo puts back the exact frames, not a conversion of :24.
        undo.Undo();
        Assert.Equal(SmpteFramerate.Fps30, document.Model.TimecodeSettings.Framerate);
        Assert.Equal(starts, document.Model.Items.Select(item => item.StartTimecodeFrames));
        Assert.False(undo.CanUndo);

        undo.Redo();
        Assert.Equal(SmpteFramerate.Fps25, document.Model.TimecodeSettings.Framerate);
        Assert.Equal([90_000, 1_499, 0], document.Model.Items.Select(item => item.StartTimecodeFrames));
    }

    [Fact]
    public void SetProjectTimecodeSettings_NoOpWhenUnchanged_RegistersNoUndo()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        CueCommands.SetProjectTimecodeSettings(ProjectTimecodeSettings.Default(), document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetProjectTimecodeSettings_LandsInTheDocumentSnapshot()
    {
        var document = CueListDocument.CreateNew();
        CueCommands.SetProjectTimecodeSettings(new ProjectTimecodeSettings { Framerate = SmpteFramerate.Fps30Drop }, document, null);

        var snapshot = CueListDocument.DecodeModel(CueListDocument.EncodeModel(document.Model));

        Assert.Equal(SmpteFramerate.Fps30Drop, snapshot.TimecodeSettings.Framerate);
    }

    [Fact]
    public void SetStartTimecode_SetsFrames_AndIsUndoable()
    {
        var item = Item(name: "a.wav", duration: 10, bookmark: []);
        var document = Seed(item);
        var undo = new UndoManager();

        CueCommands.SetStartTimecode(item.Id, 90_000, document, undo);
        Assert.Equal(90_000, document.Model.Items[0].StartTimecodeFrames);

        undo.Undo();
        Assert.Equal(0, document.Model.Items[0].StartTimecodeFrames);
        undo.Redo();
        Assert.Equal(90_000, document.Model.Items[0].StartTimecodeFrames);
    }

    [Fact]
    public void SetStartTimecode_NegativeFrames_RejectedAsNoOp()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();
        CueCommands.SetStartTimecode(item.Id, -1, document, undo);
        Assert.Equal(0, document.Model.Items[0].StartTimecodeFrames);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetStartTimecode_UnknownItemId_IsANoOp()
    {
        var undo = new UndoManager();
        CueCommands.SetStartTimecode(Guid.NewGuid(), 90_000, CueListDocument.CreateNew(), undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetLtcMuted_FlipsField_AndIsUndoable()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();

        CueCommands.SetLtcMuted(item.Id, true, document, undo);
        Assert.True(document.Model.Items[0].LtcMuted);
        Assert.Equal("Mute LTC", undo.UndoActionName);

        undo.Undo();
        Assert.False(document.Model.Items[0].LtcMuted);
        undo.Redo();
        Assert.True(document.Model.Items[0].LtcMuted);
    }

    [Fact]
    public void SetLtcMuted_NoOpWhenUnchanged_RegistersNoUndo()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();
        CueCommands.SetLtcMuted(item.Id, false, document, undo);
        Assert.False(undo.CanUndo);
        Assert.False(document.Model.Items[0].LtcMuted);
    }

    [Fact]
    public void SetLtcMuted_UnknownItemId_IsANoOp()
    {
        var undo = new UndoManager();
        CueCommands.SetLtcMuted(Guid.NewGuid(), true, CueListDocument.CreateNew(), undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetPlaysOriginalSourceAudio_FlipsField_AndIsUndoable()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();

        CueCommands.SetPlaysOriginalSourceAudio(item.Id, true, document, undo);
        Assert.True(document.Model.Items[0].PlaysOriginalSourceAudio);
        Assert.Equal("Play Original Source Audio", undo.UndoActionName);

        undo.Undo();
        Assert.False(document.Model.Items[0].PlaysOriginalSourceAudio);
        undo.Redo();
        Assert.True(document.Model.Items[0].PlaysOriginalSourceAudio);
    }

    [Fact]
    public void SetPlaysOriginalSourceAudio_NoOpWhenUnchanged_RegistersNoUndo()
    {
        var item = Item();
        var document = Seed(item);
        var undo = new UndoManager();
        CueCommands.SetPlaysOriginalSourceAudio(item.Id, false, document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetPlaysOriginalSourceAudio_UnknownItemId_IsANoOp()
    {
        var undo = new UndoManager();
        CueCommands.SetPlaysOriginalSourceAudio(Guid.NewGuid(), true, CueListDocument.CreateNew(), undo);
        Assert.False(undo.CanUndo);
    }

    // MARK: - updateMediaItem

    [Fact]
    public void UpdateMediaItem_SetsAllFourFields_InOneStep()
    {
        MediaItem a = Item(name: "a.wav"), b = Item(name: "b.wav");
        var document = DocumentWith(a, b);

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit("Intro", 600, true, true), document, null);

        var updated = document.Model.Items.First(item => item.Id == a.Id);
        Assert.Equal("Intro", updated.AlternateName);
        Assert.Equal(600, updated.StartTimecodeFrames);
        Assert.True(updated.LtcMuted);
        Assert.True(updated.PlaysOriginalSourceAudio);
    }

    [Fact]
    public void UpdateMediaItem_DoesNotTouchOtherItems()
    {
        MediaItem a = Item(name: "a.wav"), b = Item(name: "b.wav");
        var document = DocumentWith(a, b);

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit("X", 1, true, false), document, null);

        var other = document.Model.Items.First(item => item.Id == b.Id);
        Assert.Null(other.AlternateName);
        Assert.Equal(0, other.StartTimecodeFrames);
        Assert.False(other.LtcMuted);
    }

    [Fact]
    public void UpdateMediaItem_IsSingleUndoStep()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var undo = new UndoManager();

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit("Intro", 600, true, false), document, undo);
        Assert.True(undo.CanUndo);
        Assert.Equal("Edit Media", undo.UndoActionName);
        undo.Undo();

        var restored = document.Model.Items[0];
        Assert.Null(restored.AlternateName);
        Assert.Equal(0, restored.StartTimecodeFrames);
        Assert.False(restored.LtcMuted);
        Assert.True(undo.CanRedo);
    }

    [Fact]
    public void UpdateMediaItem_UnknownId_IsNoOp()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);

        CueCommands.UpdateMediaItem(Guid.NewGuid(), new MediaItemEdit("X", 999, true, false), document, null);

        Assert.Null(document.Model.Items[0].AlternateName);
        Assert.Equal(0, document.Model.Items[0].StartTimecodeFrames);
    }

    [Fact]
    public void UpdateMediaItem_NegativeFrames_ClampedToZero()
    {
        var a = Item(name: "a.wav");
        a.StartTimecodeFrames = 30;
        var document = DocumentWith(a);

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit(null, -10, false, false), document, null);

        Assert.Equal(0, document.Model.Items[0].StartTimecodeFrames);
    }

    [Fact]
    public void UpdateMediaItem_PlaysOriginalSourceAudio_RoundTrips_AndUndoRestores()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var undo = new UndoManager();

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit(null, 0, false, true), document, undo);
        Assert.True(document.Model.Items[0].PlaysOriginalSourceAudio);

        undo.Undo();
        Assert.False(document.Model.Items[0].PlaysOriginalSourceAudio);
        Assert.True(undo.CanRedo);
    }

    [Fact]
    public void UpdateMediaItem_NoOpWhenAlreadyMatches()
    {
        var a = Item(name: "a.wav");
        var document = DocumentWith(a);
        var undo = new UndoManager();

        CueCommands.UpdateMediaItem(a.Id, new MediaItemEdit(null, 0, false, false), document, undo);

        Assert.False(undo.CanUndo);
    }

    // MARK: - setCueTempo (CueCommandsSetTempoTests)

    private sealed record Env(CueListDocument Doc, Guid CueId, Guid ItemId);

    private static Env DocWithOneCue()
    {
        var typeId = Guid.NewGuid();
        var cue = Cue(1.0, typeId, name: "c");
        var item = Item(name: "x", duration: 10, cues: [cue], bookmark: []);
        var document = new CueListDocument(Model([Type("G", "#fff", id: typeId)], [item], item.Id));
        return new Env(document, cue.Id, item.Id);
    }

    private static Cue TheCue(Env env) => env.Doc.Model.Items[0].Cues[0];

    [Fact]
    public void SetCueTempo_StoresValues()
    {
        var env = DocWithOneCue();
        CueCommands.SetCueTempo(env.CueId, 120, 4, env.ItemId, env.Doc, null);
        Assert.Equal(120, TheCue(env).Bpm);
        Assert.Equal(4, TheCue(env).BeatsPerBar);
    }

    [Fact]
    public void SetCueTempo_NullClearsBoth()
    {
        var env = DocWithOneCue();
        CueCommands.SetCueTempo(env.CueId, 120, 4, env.ItemId, env.Doc, null);
        CueCommands.SetCueTempo(env.CueId, null, null, env.ItemId, env.Doc, null);
        Assert.Null(TheCue(env).Bpm);
        Assert.Null(TheCue(env).BeatsPerBar);
    }

    [Fact]
    public void SetCueTempo_IsUndoable()
    {
        var env = DocWithOneCue();
        var undo = new UndoManager();
        CueCommands.SetCueTempo(env.CueId, 120, 4, env.ItemId, env.Doc, undo);
        Assert.Equal(120, TheCue(env).Bpm);
        Assert.Equal("Change Cue Tempo", undo.UndoActionName);
        undo.Undo();
        Assert.Null(TheCue(env).Bpm);
        undo.Redo();
        Assert.Equal(120, TheCue(env).Bpm);
    }

    [Fact]
    public void SetCueTempo_ClampsBpmAndMeter()
    {
        var env = DocWithOneCue();
        CueCommands.SetCueTempo(env.CueId, 9999, 99, env.ItemId, env.Doc, null);
        Assert.Equal(400, TheCue(env).Bpm);
        Assert.Equal(16, TheCue(env).BeatsPerBar);
    }

    [Fact]
    public void SetCueTempo_OnUnknownCue_IsNoOp()
    {
        var env = DocWithOneCue();
        var snapshot = env.Doc.Model.DeepClone();
        CueCommands.SetCueTempo(Guid.NewGuid(), 120, 4, env.ItemId, env.Doc, null);
        Assert.True(env.Doc.Model.ValueEquals(snapshot));
    }

    [Fact]
    public void SetCueTempo_NaNBpm_ResolvesToNull()
    {
        var env = DocWithOneCue();
        CueCommands.SetCueTempo(env.CueId, double.NaN, 4, env.ItemId, env.Doc, null);
        Assert.Null(TheCue(env).Bpm);
    }

    [Fact]
    public void SetCueTempo_InfinityBpm_ResolvesToNull()
    {
        var env = DocWithOneCue();
        CueCommands.SetCueTempo(env.CueId, double.PositiveInfinity, 4, env.ItemId, env.Doc, null);
        Assert.Null(TheCue(env).Bpm);
    }

    [Fact]
    public void SetCueTempo_SameValue_IsNoOp()
    {
        var env = DocWithOneCue();
        var undo = new UndoManager();
        CueCommands.SetCueTempo(env.CueId, 120, 4, env.ItemId, env.Doc, undo);
        Assert.True(undo.CanUndo);

        CueCommands.SetCueTempo(env.CueId, 120, 4, env.ItemId, env.Doc, undo);
        undo.Undo();

        Assert.False(undo.CanUndo);
    }
}
