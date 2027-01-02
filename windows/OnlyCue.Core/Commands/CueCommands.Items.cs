using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Media-item list mutations. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+Items.swift</c>.</summary>
public static partial class CueCommands
{
    public static void AddItem(MediaItem item, CueListDocument document, UndoManager? undoManager) =>
        AddItems([item], document, undoManager);

    /// <summary>Appends <paramref name="items"/> in one undo step; the first
    /// becomes active when nothing was. No-op for an empty list.</summary>
    public static void AddItems(IReadOnlyList<MediaItem> items, CueListDocument document, UndoManager? undoManager)
    {
        if (items.Count == 0)
        {
            return;
        }

        var model = document.Model;
        var beforeItems = SnapshotItems(model);
        var beforeActive = model.ActiveItemId;

        model.Items.AddRange(items);
        model.ActiveItemId ??= items[0].Id;

        RegisterItemUndo(document, undoManager, items.Count == 1 ? "Add Item" : "Add Items", beforeItems, beforeActive);
    }

    /// <summary>Removes an item; when it was active, the item now at its index
    /// (else the new last one) becomes active.</summary>
    public static void RemoveItem(Guid id, CueListDocument document, UndoManager? undoManager)
    {
        var model = document.Model;
        var index = model.Items.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return;
        }

        var beforeItems = SnapshotItems(model);
        var beforeActive = model.ActiveItemId;

        model.Items.RemoveAt(index);
        if (beforeActive == id)
        {
            model.ActiveItemId = model.Items.Count == 0 ? null : model.Items[Math.Min(index, model.Items.Count - 1)].Id;
        }

        RegisterItemUndo(document, undoManager, "Remove Item", beforeItems, beforeActive);
    }

    public static void RenameItem(Guid id, string newName, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, id) is not { } item)
        {
            return;
        }

        var beforeItems = SnapshotItems(document.Model);
        var beforeActive = document.Model.ActiveItemId;

        item.Media.DisplayName = newName;

        RegisterItemUndo(document, undoManager, "Rename Item", beforeItems, beforeActive);
    }

    /// <summary>
    /// Moves the items at <paramref name="source"/> to <paramref name="destination"/>,
    /// with Foundation's <c>move(fromOffsets:toOffset:)</c> semantics: the
    /// destination is an offset in the list <i>before</i> the move. A move that
    /// changes nothing registers no undo.
    /// </summary>
    public static void ReorderItems(
        IReadOnlyCollection<int> source,
        int destination,
        CueListDocument document,
        UndoManager? undoManager)
    {
        var model = document.Model;
        var offsets = source.Where(offset => offset >= 0 && offset < model.Items.Count).Distinct().Order().ToList();
        if (offsets.Count == 0)
        {
            return;
        }

        var beforeOrder = model.Items.Select(item => item.Id).ToList();
        var beforeItems = SnapshotItems(model);
        var beforeActive = model.ActiveItemId;

        var moving = offsets.Select(offset => model.Items[offset]).ToList();
        var insertAt = Math.Clamp(destination, 0, model.Items.Count) - offsets.Count(offset => offset < destination);
        for (var index = offsets.Count - 1; index >= 0; index--)
        {
            model.Items.RemoveAt(offsets[index]);
        }

        model.Items.InsertRange(Math.Clamp(insertAt, 0, model.Items.Count), moving);
        if (model.Items.Select(item => item.Id).SequenceEqual(beforeOrder))
        {
            return;
        }

        RegisterItemUndo(document, undoManager, "Reorder Items", beforeItems, beforeActive);
    }

    /// <summary>Selection change. Deliberately not undoable: selection is view
    /// state, and undoing it is annoying.</summary>
    public static void SetActiveItem(Guid? id, CueListDocument document)
    {
        if (id == document.Model.ActiveItemId)
        {
            return;
        }

        document.Model.ActiveItemId = id;
        document.NotifyChanged();
    }

    /// <summary>Records where an export put each item in the bundle the project is saved in.
    /// Not undoable, like <see cref="RefreshBookmark"/>: undo would not move the files back, so
    /// <see cref="KeepBundlePaths"/> carries them through one (#907).</summary>
    public static void RecordBundlePaths(IReadOnlyDictionary<Guid, string> paths, CueListDocument document)
    {
        foreach (var item in document.Model.Items)
        {
            if (paths.TryGetValue(item.Id, out var path))
            {
                item.Media.BundlePath = path;
            }
        }

        document.NotifyChanged();
    }

    /// <summary>Stale-reference refresh, routed through the seam so every model
    /// write stays here. Not undoable: the user didn't ask for it.</summary>
    public static void RefreshBookmark(Guid itemId, byte[] data, CueListDocument document)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        item.Media.BookmarkData = (byte[])data.Clone();
        document.NotifyChanged();
    }

    /// <summary>
    /// User-initiated relink: repoints an existing item at a newly chosen file by
    /// replacing its media reference. The item's id, cues, lyrics and timecode
    /// survive — unlike an import, which appends a new item (#577). Undoable.
    /// </summary>
    public static void RelinkMedia(Guid itemId, MediaReference media, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var beforeItems = SnapshotItems(document.Model);
        var beforeActive = document.Model.ActiveItemId;

        item.Media = media.DeepClone();

        RegisterItemUndo(document, undoManager, "Relink Media", beforeItems, beforeActive, relinkedId: itemId);
    }

    // MARK: - Internals

    private static List<MediaItem> SnapshotItems(ProjectModel model) => model.Items.Select(item => item.DeepClone()).ToList();

    private static void RegisterItemUndo(
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        List<MediaItem> beforeItems,
        Guid? beforeActive,
        Guid? relinkedId = null) =>
        Commit(document, undoManager, actionName,
            () => RestoreItems(beforeItems, beforeActive, document, undoManager, actionName, relinkedId));

    /// <summary>Gives <paramref name="oldItems"/>, about to be restored by undo or redo, the paths
    /// that an export has recorded in <paramref name="currentItems"/> since.</summary>
    /// <param name="relinkedId">The item whose file the undone action changed. Its bundle path
    /// belongs to that file, so it is restored with it.</param>
    private static void KeepBundlePaths(List<MediaItem> currentItems, List<MediaItem> oldItems, Guid? relinkedId = null)
    {
        foreach (var item in oldItems)
        {
            if (item.Id != relinkedId && currentItems.Find(current => current.Id == item.Id) is { } current)
            {
                item.Media.BundlePath = current.Media.BundlePath;
            }
        }
    }

    private static void RestoreItems(
        List<MediaItem> oldItems,
        Guid? oldActive,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Guid? relinkedId)
    {
        var model = document.Model;
        var currentItems = SnapshotItems(model);
        var currentActive = model.ActiveItemId;

        KeepBundlePaths(currentItems, oldItems, relinkedId);
        model.Items = oldItems;
        model.ActiveItemId = oldActive;

        Commit(document, undoManager, actionName,
            () => RestoreItems(currentItems, currentActive, document, undoManager, actionName, relinkedId));
    }
}
