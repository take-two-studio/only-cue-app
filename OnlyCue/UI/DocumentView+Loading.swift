import SwiftUI

/// Loading the active song. Every load goes through `follower`, so that one
/// finishing late cannot undo a jump from the console (#898).
extension DocumentView {

    /// Runs whenever another song becomes active.
    func reloadActive() async {
        await follower.reload(document.model.activeItemID, load: loadActiveItem)
    }

    /// Loads the active media item and plays it, posting a relink alert on
    /// failure. The production reload-and-play seam shared by Auto-Next
    /// (`handleMediaDidReachEnd`) and manual song stepping (#753).
    func reloadActiveAndPlay() async {
        if await follower.loadForWindow(loadActiveItem) { engine.play() }
    }

    /// Returns false after posting the relink alert for a file that cannot be opened.
    func loadActiveItem(isWanted: @escaping @MainActor () -> Bool) async -> Bool {
        do {
            try await MediaImporter.loadActive(
                into: document,
                engine: engine,
                documentDirectory: documentDirectory,
                isWanted: isWanted
            )
            return true
        } catch {
            if let item = document.model.activeItem {
                pendingAlert = .relink(itemID: item.id, displayName: item.media.displayName)
            }
            return false
        }
    }
}
