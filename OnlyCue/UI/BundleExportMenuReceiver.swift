import SwiftUI

/// View modifier that listens for `.exportBundleRequested` and routes it to
/// `BundleExportAction` (#640). Same pattern as `CueTransferMenuReceiver`.
struct BundleExportMenuReceiver: ViewModifier {

    @ObservedObject var document: CueListDocument
    let documentDirectory: URL?

    func body(content: Content) -> some View {
        content
            .onReceive(NotificationCenter.default.publisher(for: .exportBundleRequested)) { _ in
                BundleExportAction.export(from: document, documentDirectory: documentDirectory)
            }
    }
}

extension View {
    func bundleExportMenuReceiver(document: CueListDocument, documentDirectory: URL?) -> some View {
        modifier(BundleExportMenuReceiver(document: document, documentDirectory: documentDirectory))
    }
}
