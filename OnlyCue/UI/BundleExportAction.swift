import AppKit

/// Wires the File menu's **Export Bundle…** action (#640). Collects the project
/// and every audio file it references into a self-contained folder:
///
/// ```
/// My Show/
/// ├── My Show.cuelist   # bundlePath stamped on each item
/// └── media/            # every referenced file, deduped, collision-renamed
/// ```
///
/// The recipient opens the ordinary `.cuelist` inside and the media auto-attaches
/// (#641). Holds the AppKit concerns — `NSSavePanel`, the option-C `NSAlert` —
/// out of the SwiftUI body; the pure layout is `BundleLayout`. Not unit-tested
/// (thin I/O); verified by running the app.
enum BundleExportAction {

    @MainActor
    static func export(from document: CueListDocument, documentDirectory: URL?) {
        let model = document.model

        // Locate every item's source file with the two-step locator (#636/#638).
        let sources = model.items.map { item in
            BundleLayout.Source(
                id: item.id,
                name: item.media.displayName,
                url: MediaReveal.revealURL(for: item.media)
            )
        }
        let layout = BundleLayout.plan(sources)

        // Option C: warn before writing when some files can't be included.
        if !layout.missing.isEmpty, !confirmMissing(count: layout.missing.count) {
            return
        }

        let panel = NSSavePanel()
        panel.nameFieldStringValue = model.name.isEmpty ? String(localized: "Untitled") : model.name
        panel.canCreateDirectories = true
        panel.prompt = String(localized: "Export")
        panel.nameFieldLabel = String(localized: "Bundle Name:")
        panel.message = String(localized: "Choose where to save the bundle folder.")
        guard panel.runModal() == .OK, let destination = panel.url else { return }

        do {
            let media = destination.appendingPathComponent("media", isDirectory: true)
            let layout = BundleLayout.plan(sources, keepingNamesIn: media)
            try ExportFolder.write(
                layout: layout,
                to: destination,
                documentDirectory: documentDirectory,
                openDocuments: NSDocumentController.shared.documents.compactMap(\.fileURL)
            ) {
                try BundleWriter.write(layout: layout, model: model, to: $0)
            }
            // The folder's name also names the `.cuelist` inside it.
            let cuelist = destination.appendingPathComponent(destination.lastPathComponent + ".cuelist")
            keepOpenDocumentInStep(with: cuelist, layout: layout, document: document)
        } catch is ExportFolder.WouldLoseFilesError {
            presentError(message: ExportFolder.wouldLoseFilesMessage)
        } catch {
            presentError(message: String(localized: "The bundle could not be exported."))
        }
    }

    /// After a bundle replaced itself, its open project's file is a new one.
    /// Without this, the next save would report that another app changed the file,
    /// and would drop the `bundlePath` of media added since the last export (#907).
    @MainActor
    private static func keepOpenDocumentInStep(with cuelist: URL, layout: BundleLayout, document: CueListDocument) {
        let path = cuelist.resolvingSymlinksInPath().path
        // `ExportFolder` refuses to replace a folder holding another open project.
        guard let open = NSDocumentController.shared.documents.first(where: {
            $0.fileURL?.resolvingSymlinksInPath().path == path
        }) else { return }
        let attributes = try? FileManager.default.attributesOfItem(atPath: path)
        open.fileModificationDate = attributes?[.modificationDate] as? Date
        CueCommands.recordBundlePaths(layout.bundlePathByItem, in: document)
    }

    /// Option-C confirmation. Returns true to export the rest anyway.
    @MainActor
    private static func confirmMissing(count: Int) -> Bool {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = count == 1
            ? String(localized: "1 media file can’t be included")
            : String(localized: "\(count) media files can’t be included")
        alert.informativeText = String(localized: """
        These files couldn’t be located on this Mac, so they won’t be in the \
        bundle and the recipient will need to relink them. Export the rest anyway?
        """)
        alert.addButton(withTitle: String(localized: "Continue"))
        alert.addButton(withTitle: String(localized: "Cancel"))
        return alert.runModal() == .alertFirstButtonReturn
    }

    @MainActor
    private static func presentError(message: String) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = String(localized: "Bundle Export Failed")
        alert.informativeText = message
        alert.addButton(withTitle: String(localized: "OK"))
        alert.runModal()
    }
}
