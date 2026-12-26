import AppKit
import SwiftUI

/// Connects a document window to Follow MA2 (#898), and gives it up when the
/// window closes.
private struct MA2FollowHost: ViewModifier {

    let view: DocumentView
    private var follower: MA2FollowPlayer { view.follower }

    func body(content: Content) -> some View {
        content
            .environment(\.ma2FollowPlayer, follower)
            .onAppear(perform: connect)
            // `connect` captures the folder that missing media is looked up in.
            .onChange(of: view.documentDirectory) { _, _ in connect() }
            .onChange(of: MSCReceiver.shared.status) { _, status in
                // Turning receiving back on must not start moving things again.
                if status == .off { MA2FollowCoordinator.shared.stop(follower) }
            }
            .onDisappear(perform: close)
            // SwiftUI does not always report a closed window as disappeared.
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.willCloseNotification)) { note in
                if let window = note.object as? NSWindow, window === view.documentWindow { close() }
            }
    }

    private func connect() {
        // Holds on to the window until `close` disconnects it.
        follower.connect(document: view.document, engine: view.engine, load: view.loadActiveItem)
    }

    private func close() {
        MA2FollowCoordinator.shared.stop(follower)
        follower.disconnect()
    }
}

extension View {
    func ma2FollowHosted(for view: DocumentView) -> some View {
        modifier(MA2FollowHost(view: view))
    }
}

private struct MA2FollowPlayerKey: EnvironmentKey {
    static let defaultValue: MA2FollowPlayer? = nil
}

extension EnvironmentValues {
    /// The window's follower, for `MA2FollowPill`. `nil` outside a document window.
    var ma2FollowPlayer: MA2FollowPlayer? {
        get { self[MA2FollowPlayerKey.self] }
        set { self[MA2FollowPlayerKey.self] = newValue }
    }
}
