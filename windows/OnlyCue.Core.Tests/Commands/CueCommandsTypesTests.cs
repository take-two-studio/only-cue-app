using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>Mirrors <c>CueCommandsTypesTests</c> and <c>CueCommandsVisibilityTests</c>.</summary>
public sealed class CueCommandsTypesTests
{
    [Fact]
    public void AddCuePointType_Appends_UndoRemoves()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var initialCount = document.Model.CuePointTypes.Count;
        var newType = Type("Lighting", "#FF6B6B");

        CueCommands.AddCuePointType(newType, document, undo);
        Assert.Equal(initialCount + 1, document.Model.CuePointTypes.Count);
        Assert.Equal(newType.Id, document.Model.CuePointTypes[^1].Id);
        Assert.Equal("Add Type", undo.UndoActionName);

        undo.Undo();
        Assert.Equal(initialCount, document.Model.CuePointTypes.Count);
    }

    [Fact]
    public void SetCuePointTypeName_Updates_UndoRestores()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var typeId = document.Model.CuePointTypes[0].Id;
        var originalName = document.Model.CuePointTypes[0].Name;

        CueCommands.SetCuePointTypeName(typeId, "Lighting", document, undo);
        Assert.Equal("Lighting", document.Model.CuePointTypes[0].Name);

        undo.Undo();
        Assert.Equal(originalName, document.Model.CuePointTypes[0].Name);
    }

    [Fact]
    public void SetCuePointTypeColor_Updates_UndoRestores()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var typeId = document.Model.CuePointTypes[0].Id;
        var originalColor = document.Model.CuePointTypes[0].ColorHex;

        CueCommands.SetCuePointTypeColor(typeId, "#FF6B6B", document, undo);
        Assert.Equal("#FF6B6B", document.Model.CuePointTypes[0].ColorHex);

        undo.Undo();
        Assert.Equal(originalColor, document.Model.CuePointTypes[0].ColorHex);
    }

    [Fact]
    public void SetCuePointTypeHotkey_SetsTarget_UndoRestores()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var typeId = document.Model.CuePointTypes[0].Id;

        CueCommands.SetCuePointTypeHotkey(typeId, 1, document, undo);
        Assert.Equal(1, document.Model.CuePointTypes[0].Hotkey);

        undo.Undo();
        Assert.Null(document.Model.CuePointTypes[0].Hotkey);
    }

    [Fact]
    public void SetCuePointTypeHotkey_ClearsPriorHolder_UndoRestoresBoth()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();
        var typeA = document.Model.CuePointTypes[0].Id;
        var typeB = Type("Sound", "#FF6B6B");
        CueCommands.AddCuePointType(typeB, document, undo);
        CueCommands.SetCuePointTypeHotkey(typeA, 1, document, undo);

        CueCommands.SetCuePointTypeHotkey(typeB.Id, 1, document, undo);
        Assert.Equal(1, document.Model.CuePointTypes.First(type => type.Id == typeB.Id).Hotkey);
        Assert.Null(document.Model.CuePointTypes.First(type => type.Id == typeA).Hotkey);

        undo.Undo();
        Assert.Equal(1, document.Model.CuePointTypes.First(type => type.Id == typeA).Hotkey);
        Assert.Null(document.Model.CuePointTypes.First(type => type.Id == typeB.Id).Hotkey);
    }

    [Fact]
    public void RemoveCuePointType_ReassignsReferencedCues_AndDeletes_UndoRestoresBoth()
    {
        var document = DocumentWithItem();
        var undo = new UndoManager();
        var defaultId = document.Model.DefaultCuePointTypeId!.Value;
        var lighting = Type("Lighting", "#FF6B6B");
        CueCommands.AddCuePointType(lighting, document, undo);
        CueCommands.AddCueAtPlayhead(1.0, document, undo);
        CueCommands.AddCueAtPlayhead(2.0, document, undo);
        foreach (var cueId in ActiveCues(document).Select(cue => cue.Id).ToList())
        {
            CueCommands.SetType(cueId, lighting.Id, document, undo);
        }

        Assert.All(ActiveCues(document), cue => Assert.Equal(lighting.Id, cue.TypeId));

        CueCommands.RemoveCuePointType(lighting.Id, defaultId, document, undo);
        Assert.DoesNotContain(document.Model.CuePointTypes, type => type.Id == lighting.Id);
        Assert.All(ActiveCues(document), cue => Assert.Equal(defaultId, cue.TypeId));
        Assert.Equal("Delete Type", undo.UndoActionName);

        undo.Undo();
        Assert.Contains(document.Model.CuePointTypes, type => type.Id == lighting.Id);
        Assert.All(ActiveCues(document), cue => Assert.Equal(lighting.Id, cue.TypeId));
    }

    [Fact]
    public void RemoveCuePointType_ReassignsAcrossEveryItem()
    {
        var lighting = Type("Lighting");
        var general = Type("General");
        var document = DocumentWith(Item(cues: [Cue(1, lighting.Id)]), Item(cues: [Cue(1, lighting.Id)]));
        document.Model.CuePointTypes = [general, lighting];

        CueCommands.RemoveCuePointType(lighting.Id, general.Id, document, null);

        Assert.All(document.Model.Items.SelectMany(item => item.Cues), cue => Assert.Equal(general.Id, cue.TypeId));
    }

    [Fact]
    public void ProjectLevelUndo_DoesNotRevertTheActiveItem()
    {
        // ProjectSnapshot excludes activeItemID on purpose: undoing a type change
        // after switching items must not silently move the selection.
        MediaItem first = Item(name: "a"), second = Item(name: "b");
        var document = DocumentWith(first, second);
        var undo = new UndoManager();
        var lighting = Type("Lighting");
        CueCommands.AddCuePointType(lighting, document, undo);
        CueCommands.RemoveCuePointType(lighting.Id, document.Model.CuePointTypes[0].Id, document, undo);

        CueCommands.SetActiveItem(second.Id, document);
        undo.Undo();

        Assert.Equal(second.Id, document.Model.ActiveItemId);
    }

    // MARK: - visibility (CueCommandsVisibilityTests)

    private static CueListDocument WithThreeTypes()
    {
        var document = CueListDocument.CreateNew();
        document.Model.CuePointTypes = [Type("Lighting", "#FF0000"), Type("Sound", "#00FF00"), Type("Video", "#0000FF")];
        return document;
    }

    private static bool Visibility(CueListDocument document, Guid id) =>
        document.Model.CuePointTypes.FirstOrDefault(type => type.Id == id)?.IsVisible ?? false;

    [Fact]
    public void SetVisibility_HidesAndShows_WithUndoAndRedo()
    {
        var document = WithThreeTypes();
        var undo = new UndoManager();
        var lighting = document.Model.CuePointTypes[0];
        Assert.True(lighting.IsVisible);

        CueCommands.SetCuePointTypeVisibility(lighting.Id, false, document, undo);
        Assert.False(Visibility(document, lighting.Id));
        Assert.Equal("Hide Type Lane", undo.UndoActionName);

        undo.Undo();
        Assert.True(Visibility(document, lighting.Id));

        undo.Redo();
        Assert.False(Visibility(document, lighting.Id));
    }

    [Fact]
    public void VisibilityChange_LandsInTheDocumentSnapshot()
    {
        var document = WithThreeTypes();
        var lighting = document.Model.CuePointTypes[0];
        CueCommands.SetCuePointTypeVisibility(lighting.Id, false, document, null);

        var snapshot = CueListDocument.DecodeModel(CueListDocument.EncodeModel(document.Model));

        Assert.False(snapshot.CuePointTypes.First(type => type.Id == lighting.Id).IsVisible);
    }

    [Fact]
    public void ShowAll_RevealsEveryHiddenLane_InOneUndoStep()
    {
        var document = WithThreeTypes();
        var undo = new UndoManager();
        foreach (var type in document.Model.CuePointTypes.ToList())
        {
            CueCommands.SetCuePointTypeVisibility(type.Id, false, document, null);
        }

        Assert.All(document.Model.CuePointTypes, type => Assert.False(type.IsVisible));

        CueCommands.ShowAllCuePointTypes(document, undo);
        Assert.All(document.Model.CuePointTypes, type => Assert.True(type.IsVisible));

        undo.Undo();
        Assert.All(document.Model.CuePointTypes, type => Assert.False(type.IsVisible));
    }
}
