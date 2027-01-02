import Foundation

/// The song of an open plugin export sheet, as the document has it now: OSC and MIDI
/// reach the document while the sheet or its folder picker is open (#960).
@MainActor
struct MA2PluginExportSource {

    /// The song when the sheet opened.
    let item: MediaItem
    let document: CueListDocument
    let undoManager: UndoManager?
    /// In Show mode cues are read-only, so missing numbers stay missing.
    let isReadOnly: Bool

    private var current: MediaItem? { document.model.items.first { $0.id == item.id } }

    /// How many cues get a number when the plugin is exported.
    var cuesToNumber: Int {
        isReadOnly ? 0 : CueNumberAutoFill.assignments(for: current?.cues ?? []).count
    }

    /// The song as it is exported: missing numbers filled in, on a copy.
    func itemToExport() -> MediaItem {
        var exported = current ?? item
        exported.alternateName = item.resolvedName   // the name that the sheet shows
        let cues = current?.cues ?? []   // a song that is gone has nothing to export
        exported.cues = isReadOnly ? cues : CueNumberAutoFill.filled(cues)
        return exported
    }

    func saveTarget(_ target: MA2PushTarget) {
        CueCommands.setMA2PushTarget(target, itemID: item.id, document: document, undoManager: undoManager)
    }

    /// Writes the numbers of `itemToExport` to the document, as one undo step. Call it
    /// right after the export, so that both have the same numbers.
    func saveNumbers() {
        guard !isReadOnly else { return }
        CueCommands.autoFillCueNumbers(itemID: item.id, document: document, undoManager: undoManager)
    }
}
