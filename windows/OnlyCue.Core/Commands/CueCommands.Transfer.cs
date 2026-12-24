using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>How an imported cue list combines with the active item's cues.
/// Mirrors Swift <c>CueCommands.CueImportMode</c>.</summary>
public enum CueImportMode
{
    Replace,
    Add
}

/// <summary><c>.occues</c> import. Mirrors Swift <c>OnlyCue/Commands/CueCommands+Transfer.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>
    /// Applies a decoded <c>.occues</c> payload to the active item: its types are
    /// reconciled additively into the catalog, its cues remapped onto them, and
    /// both written in one "Import Cue List" undo step. No-op without an active item.
    /// </summary>
    public static void ImportCueList(CueListExport export, CueImportMode mode, CueListDocument document, UndoManager? undoManager)
    {
        if (document.Model.ActiveItemIndex() is not { } itemIndex)
        {
            return;
        }

        var reconciliation = CueListTransfer.ReconcileTypes(export.CuePointTypes, document.Model.CuePointTypes);
        var importedCues = CueListTransfer.ReconcileCues(export.Cues, reconciliation.IdMap);

        MutateProject(document, undoManager, "Import Cue List", model =>
        {
            model.CuePointTypes.AddRange(reconciliation.TypesToAdd);
            if (mode == CueImportMode.Replace)
            {
                model.Items[itemIndex].Cues = importedCues;
            }
            else
            {
                model.Items[itemIndex].Cues.AddRange(importedCues);
            }
        });
    }
}
