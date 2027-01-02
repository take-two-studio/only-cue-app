import SwiftUI

/// View modifier that listens for `.exportMA2PluginRequested` (#683/#688),
/// resolves the target media item (notification object = `MediaItem.ID`, nil =
/// active item), and presents `MA2PluginExportSheet`. Writes to the document go
/// through `MA2PluginExportSource` and `CueCommands`, never directly. The pre-flight / save-panel / write-error handling lives in the
/// sheet.
struct MA2PluginExportPresenter: ViewModifier {

    /// Observed, because OSC and MIDI can add cues while the sheet is open.
    @ObservedObject var document: CueListDocument
    let undoManager: UndoManager?
    let isReadOnly: Bool

    @State private var presentedItem: MediaItem?

    func body(content: Content) -> some View {
        content
            .onMenuCommand(.exportMA2PluginRequested) { note in
                let requestedID = note.object as? MediaItem.ID
                let itemID = requestedID ?? document.model.activeItemID
                presentedItem = document.model.items.first { $0.id == itemID }
            }
            .sheet(item: $presentedItem) { item in
                MA2PluginExportSheet(
                    source: MA2PluginExportSource(
                        item: item, document: document, undoManager: undoManager, isReadOnly: isReadOnly
                    ),
                    cuePointTypes: document.model.cuePointTypes,
                    framerate: document.model.timecodeSettings.framerate,
                    onDismiss: { presentedItem = nil }
                )
            }
    }
}

extension View {
    func ma2PluginExport(document: CueListDocument, undoManager: UndoManager?, isReadOnly: Bool) -> some View {
        modifier(MA2PluginExportPresenter(document: document, undoManager: undoManager, isReadOnly: isReadOnly))
    }
}
