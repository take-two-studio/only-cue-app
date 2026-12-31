import SwiftUI

/// View modifier that listens for `.exportPotPlayerRequested` and routes it to
/// `PotPlayerExportAction`. Same pattern as `BundleExportMenuReceiver`.
struct PotPlayerExportMenuReceiver: ViewModifier {

    @ObservedObject var document: CueListDocument
    let documentURL: URL?

    func body(content: Content) -> some View {
        content
            .onReceive(NotificationCenter.default.publisher(for: .exportPotPlayerRequested)) { _ in
                PotPlayerExportAction.export(from: document, documentURL: documentURL)
            }
    }
}

extension View {
    func potPlayerExportMenuReceiver(document: CueListDocument, documentURL: URL?) -> some View {
        modifier(PotPlayerExportMenuReceiver(document: document, documentURL: documentURL))
    }
}
