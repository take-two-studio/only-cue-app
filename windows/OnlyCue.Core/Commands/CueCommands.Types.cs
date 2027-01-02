using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Cue-type catalog mutations and the project-wide undo seam. Mirrors
/// Swift <c>OnlyCue/Commands/CueCommands+Types.swift</c>.</summary>
public static partial class CueCommands
{
    public static void AddCuePointType(CuePointType type, CueListDocument document, UndoManager? undoManager)
    {
        var copy = type.DeepClone();
        MutateTypes(document, undoManager, "Add Type", types =>
        {
            types.Add(copy);
            return types;
        });
    }

    public static void SetCuePointTypeName(Guid id, string newName, CueListDocument document, UndoManager? undoManager) =>
        UpdateType(id, document, undoManager, "Rename Type", type => type.Name = newName);

    public static void SetCuePointTypeColor(Guid id, string newColorHex, CueListDocument document, UndoManager? undoManager) =>
        UpdateType(id, document, undoManager, "Change Type Color", type => type.ColorHex = newColorHex);

    /// <summary>Shows or hides a type's lane in the timeline breakdown
    /// (<c>CuePointType.IsVisible</c>, persisted). Touches no cues.</summary>
    public static void SetCuePointTypeVisibility(Guid id, bool isVisible, CueListDocument document, UndoManager? undoManager) =>
        UpdateType(id, document, undoManager, isVisible ? "Show Type Lane" : "Hide Type Lane", type => type.IsVisible = isVisible);

    /// <summary>Marks every type visible in one undo step — the "+N hidden"
    /// affordance. Registers a step even when none were hidden, as Swift does.</summary>
    public static void ShowAllCuePointTypes(CueListDocument document, UndoManager? undoManager) =>
        MutateTypes(document, undoManager, "Show All Type Lanes", types =>
        {
            foreach (var type in types)
            {
                type.IsVisible = true;
            }

            return types;
        });

    /// <summary>
    /// Removes a type and reassigns every cue referencing it, in every item, to
    /// <paramref name="reassignTo"/> — one undo step restoring both. The caller
    /// blocks deleting the last type and confirms first (<see cref="TypeDeletionPlan"/>).
    /// </summary>
    public static void RemoveCuePointType(Guid id, Guid reassignTo, CueListDocument document, UndoManager? undoManager) =>
        MutateProject(document, undoManager, "Delete Type", model =>
        {
            foreach (var cue in model.Items.SelectMany(item => item.Cues).Where(cue => cue.TypeId == id))
            {
                cue.TypeId = reassignTo;
            }

            model.CuePointTypes.RemoveAll(type => type.Id == id);
        });

    /// <summary>Sets a type's hotkey with move semantics: another type already
    /// holding the digit loses it, in the same undo step.</summary>
    public static void SetCuePointTypeHotkey(Guid id, int? newHotkey, CueListDocument document, UndoManager? undoManager) =>
        MutateTypes(document, undoManager, "Change Type Hotkey", types =>
        {
            foreach (var type in types)
            {
                if (type.Id == id)
                {
                    type.Hotkey = newHotkey;
                }
                else if (newHotkey is { } key && type.Hotkey == key)
                {
                    type.Hotkey = null;
                }
            }

            return types;
        });

    // MARK: - Internals

    private static void UpdateType(
        Guid id,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Action<CuePointType> update) =>
        MutateTypes(document, undoManager, actionName, types =>
        {
            foreach (var type in types.Where(type => type.Id == id))
            {
                update(type);
            }

            return types;
        });

    /// <summary>
    /// The wide undo seam: snapshots the type catalog and every item, and
    /// restores both on undo. For mutations that cross the type/cue boundary
    /// (deleting a type, importing a cue list). <paramref name="change"/> edits
    /// the live model in place. The active item is deliberately not part of the
    /// snapshot, so undoing a type change after switching items keeps the
    /// user's selection.
    /// </summary>
    public static void MutateProject(
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Action<ProjectModel> change)
    {
        var snapshot = ProjectSnapshot.Of(document.Model);
        change(document.Model);
        Commit(document, undoManager, actionName, () => RestoreProject(snapshot, document, undoManager, actionName));
    }

    private static void RestoreProject(
        ProjectSnapshot snapshot,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName)
    {
        var current = ProjectSnapshot.Of(document.Model);
        snapshot.ApplyTo(document.Model);
        Commit(document, undoManager, actionName, () => RestoreProject(current, document, undoManager, actionName));
    }

    private sealed record ProjectSnapshot(List<CuePointType> CuePointTypes, List<MediaItem> Items)
    {
        public static ProjectSnapshot Of(ProjectModel model) => new(
            model.CuePointTypes.Select(type => type.DeepClone()).ToList(),
            model.Items.Select(item => item.DeepClone()).ToList());

        public void ApplyTo(ProjectModel model)
        {
            model.CuePointTypes = CuePointTypes;
            KeepBundlePaths(model.Items, Items);
            model.Items = Items;
        }
    }

    private static void MutateTypes(
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Func<List<CuePointType>, List<CuePointType>> change)
    {
        var before = document.Model.CuePointTypes.Select(type => type.DeepClone()).ToList();
        document.Model.CuePointTypes = change(document.Model.CuePointTypes.Select(type => type.DeepClone()).ToList());
        Commit(document, undoManager, actionName, () => RestoreTypes(before, document, undoManager, actionName));
    }

    private static void RestoreTypes(
        List<CuePointType> oldTypes,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName)
    {
        var current = document.Model.CuePointTypes.Select(type => type.DeepClone()).ToList();
        document.Model.CuePointTypes = oldTypes;
        Commit(document, undoManager, actionName, () => RestoreTypes(current, document, undoManager, actionName));
    }
}
