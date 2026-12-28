import Foundation

@MainActor
extension CueCommands {

    static func addItem(
        _ item: MediaItem,
        to document: CueListDocument,
        undoManager: UndoManager?
    ) {
        addItems([item], to: document, undoManager: undoManager)
    }

    static func addItems(
        _ items: [MediaItem],
        to document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard !items.isEmpty else { return }
        let beforeItems = document.model.items
        let beforeActive = document.model.activeItemID

        document.model.items.append(contentsOf: items)
        if document.model.activeItemID == nil, let firstID = items.first?.id {
            document.model.activeItemID = firstID
        }

        registerItemUndo(
            document: document,
            undoManager: undoManager,
            actionName: items.count == 1 ? "Add Item" : "Add Items",
            beforeItems: beforeItems,
            beforeActive: beforeActive
        )
    }

    static func removeItem(
        id: MediaItem.ID,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard let index = document.model.items.firstIndex(where: { $0.id == id }) else { return }
        let beforeItems = document.model.items
        let beforeActive = document.model.activeItemID

        document.model.items.remove(at: index)
        if beforeActive == id {
            document.model.activeItemID = nextActiveID(after: index, in: document.model.items)
        }

        registerItemUndo(
            document: document,
            undoManager: undoManager,
            actionName: "Remove Item",
            beforeItems: beforeItems,
            beforeActive: beforeActive
        )
    }

    static func renameItem(
        id: MediaItem.ID,
        to newName: String,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard let index = document.model.items.firstIndex(where: { $0.id == id }) else { return }
        let beforeItems = document.model.items
        let beforeActive = document.model.activeItemID

        document.model.items[index].media.displayName = newName

        registerItemUndo(
            document: document,
            undoManager: undoManager,
            actionName: "Rename Item",
            beforeItems: beforeItems,
            beforeActive: beforeActive
        )
    }

    static func reorderItems(
        from source: IndexSet,
        to destination: Int,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        let beforeItems = document.model.items
        let beforeActive = document.model.activeItemID

        document.model.items.move(fromOffsets: source, toOffset: destination)
        guard document.model.items != beforeItems else { return }

        registerItemUndo(
            document: document,
            undoManager: undoManager,
            actionName: "Reorder Items",
            beforeItems: beforeItems,
            beforeActive: beforeActive
        )
    }

    /// Selection change. Not registered with undo on purpose: selection is a
    /// view-state concern, and undoing selection is annoying.
    static func setActiveItem(id: MediaItem.ID?, in document: CueListDocument) {
        guard id != document.model.activeItemID else { return }
        document.model.activeItemID = id
    }

    /// Stale-bookmark refresh routed through the seam so all `ProjectModel`
    /// writes stay in this file. Not undoable: the user didn't ask for this,
    /// the OS did.
    static func refreshBookmark(itemID: MediaItem.ID, to data: Data, in document: CueListDocument) {
        guard let index = document.model.items.firstIndex(where: { $0.id == itemID }) else { return }
        document.model.items[index].media.bookmarkData = data
    }

    /// Records where an export put each item in the bundle the project is saved in.
    /// Not undoable, like `refreshBookmark`: undo would not move the files back, so
    /// `keepingBundlePaths` carries them through one.
    static func recordBundlePaths(_ paths: [MediaItem.ID: String], in document: CueListDocument) {
        for index in document.model.items.indices {
            guard let path = paths[document.model.items[index].id] else { continue }
            document.model.items[index].media.bundlePath = path
        }
    }

    /// User-initiated relink: repoint an existing item at a newly chosen file by
    /// overwriting its `media` reference in place. The item's `id`, `cues`,
    /// lyrics, and timecode are preserved — unlike import, which appends a new
    /// item with empty cues (#577). Undoable, unlike `refreshBookmark`.
    static func relinkMedia(
        itemID: MediaItem.ID,
        to media: MediaReference,
        in document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard let index = document.model.items.firstIndex(where: { $0.id == itemID }) else { return }
        let beforeItems = document.model.items
        let beforeActive = document.model.activeItemID

        document.model.items[index].media = media

        registerItemUndo(
            document: document,
            undoManager: undoManager,
            actionName: "Relink Media",
            beforeItems: beforeItems,
            beforeActive: beforeActive,
            relinkedID: itemID
        )
    }

    // MARK: - Internals

    fileprivate static func registerItemUndo(
        document: CueListDocument,
        undoManager: UndoManager?,
        actionName: String,
        beforeItems: [MediaItem],
        beforeActive: MediaItem.ID?,
        relinkedID: MediaItem.ID? = nil
    ) {
        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        undoManager?.registerUndo(withTarget: document) { doc in
            Self.restoreItems(
                to: beforeItems,
                activeID: beforeActive,
                document: doc,
                undoManager: undoManager,
                actionName: actionName,
                relinkedID: relinkedID
            )
        }
        undoManager?.setActionName(actionName)
    }

    /// `oldItems`, about to be restored by undo or redo, with the paths an export has
    /// recorded in `currentItems` since.
    nonisolated static func keepingBundlePaths(
        of currentItems: [MediaItem],
        in oldItems: [MediaItem],
        except relinkedID: MediaItem.ID? = nil
    ) -> [MediaItem] {
        let currentPaths = Dictionary(
            currentItems.map { ($0.id, $0.media.bundlePath) },
            uniquingKeysWith: { first, _ in first }
        )
        return oldItems.map { item in
            guard item.id != relinkedID, let path = currentPaths[item.id] else { return item }
            var item = item
            item.media.bundlePath = path
            return item
        }
    }

    /// - Parameter relinkedID: the item whose file the undone action changed. Its
    ///   `bundlePath` belongs to that file, so it is restored with it.
    fileprivate static func restoreItems(
        to oldItems: [MediaItem],
        activeID oldActive: MediaItem.ID?,
        document: CueListDocument,
        undoManager: UndoManager?,
        actionName: String,
        relinkedID: MediaItem.ID? = nil
    ) {
        let currentItems = document.model.items
        let currentActive = document.model.activeItemID

        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        document.model.items = keepingBundlePaths(of: currentItems, in: oldItems, except: relinkedID)
        document.model.activeItemID = oldActive

        undoManager?.registerUndo(withTarget: document) { doc in
            Self.restoreItems(
                to: currentItems,
                activeID: currentActive,
                document: doc,
                undoManager: undoManager,
                actionName: actionName,
                relinkedID: relinkedID
            )
        }
        undoManager?.setActionName(actionName)
    }

    fileprivate static func nextActiveID(after removedIndex: Int, in items: [MediaItem]) -> MediaItem.ID? {
        guard !items.isEmpty else { return nil }
        let nextIndex = min(removedIndex, items.count - 1)
        return items[nextIndex].id
    }
}
