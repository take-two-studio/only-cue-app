import AppKit

/// Wires the File menu's **Export PotPlayer Bookmarks…** action. Copies every
/// located video into a chosen folder and writes a paired `.pbf` beside each so
/// PotPlayer (Windows) can auto-load OnlyCue's cues as jump-to bookmarks.
///
/// Mirrors `BundleExportAction`: same source-location + option-C "some files
/// missing" warning + `NSSavePanel` shell, but delegates the write to
/// `PotPlayerBundleWriter` (flat videos + `.pbf`, no `.cuelist`). Not
/// unit-tested (thin I/O); verified by running the app.
enum PotPlayerExportAction {

    @MainActor
    static func export(from document: CueListDocument, documentURL: URL?) {
        let model = document.model

        let sources = model.items.map { item in
            BundleLayout.Source(
                id: item.id,
                name: item.media.displayName,
                url: MediaReveal.revealURL(for: item.media)
            )
        }

        let missingCount = sources.filter { $0.url == nil }.count
        if missingCount > 0, !confirmMissing(count: missingCount) {
            return
        }

        let panel = NSSavePanel()
        panel.nameFieldStringValue = ExportFolder.suggestedName(projectName: model.name, documentURL: documentURL)
        panel.canCreateDirectories = true
        panel.prompt = String(localized: "Export")
        panel.nameFieldLabel = String(localized: "Folder Name:")
        panel.message = String(localized: "Choose where to save the PotPlayer bookmark folder.")
        guard panel.runModal() == .OK, let destination = panel.url else { return }

        let openDocuments = NSDocumentController.shared.documents.compactMap(\.fileURL)
        do {
            let layout = PotPlayerBundleWriter.layout(for: sources, in: destination)
            try ExportFolder.write(
                layout: layout,
                to: destination,
                documentURL: documentURL,
                openDocuments: openDocuments,
                otherProjectsMedia: OpenProjects.media(besides: document, files: openDocuments.filter { $0 != documentURL })
            ) {
                try PotPlayerBundleWriter.write(layout: layout, model: model, to: $0)
            }
        } catch {
            presentError(message: ExportFolder.message(for: error) ?? String(localized: "The PotPlayer bookmarks could not be exported."))
        }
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
        These files couldn’t be located on this Mac, so no bookmarks will be \
        written for them. Export the rest anyway?
        """)
        alert.addButton(withTitle: String(localized: "Continue"))
        alert.addButton(withTitle: String(localized: "Cancel"))
        return alert.runModal() == .alertFirstButtonReturn
    }

    @MainActor
    private static func presentError(message: String) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = String(localized: "PotPlayer Export Failed")
        alert.informativeText = message
        alert.addButton(withTitle: String(localized: "OK"))
        alert.runModal()
    }
}
