import SwiftUI

private struct IsDocumentInFrontKey: EnvironmentKey {
    static let defaultValue = false
}

extension EnvironmentValues {
    /// Whether this document's window is the key window. Set by `DocumentView`.
    var isDocumentInFront: Bool {
        get { self[IsDocumentInFrontKey.self] }
        set { self[IsDocumentInFrontKey.self] = newValue }
    }
}

extension WindowScope {

    private static let documentKey = "document"

    /// A command on one song, from that song's own menu. It names its document,
    /// because right-clicking a window does not bring it to the front.
    static func command(_ name: Notification.Name, itemID: MediaItem.ID, from document: CueListDocument) -> Notification {
        Notification(name: name, object: itemID, userInfo: [documentKey: document])
    }

    /// Whether a command is for this document: the one it names, otherwise the one in front.
    static func shouldHandle(
        _ command: Notification,
        in document: CueListDocument?,
        isFrontmost: Bool,
        openWindowCount: Int
    ) -> Bool {
        if let sender = command.userInfo?[documentKey] as? CueListDocument { return sender === document }
        return shouldHandle(isFrontmost: isFrontmost, openWindowCount: openWindowCount)
    }
}

private struct MenuCommandReceiver: ViewModifier {

    let name: Notification.Name
    let document: CueListDocument?
    let perform: (Notification) -> Void

    @Environment(\.isDocumentInFront) private var isDocumentInFront

    func body(content: Content) -> some View {
        content.onReceive(NotificationCenter.default.publisher(for: name)) { command in
            guard WindowScope.shouldHandle(
                command,
                in: document,
                isFrontmost: isDocumentInFront,
                openWindowCount: WindowScope.openDocumentCount
            ) else { return }
            perform(command)
        }
    }
}

extension View {
    /// Runs a menu command in the document it is for. Use this and not `onReceive`:
    /// the notification reaches every open document (#889).
    ///
    /// - Parameter document: needed for commands that a song's own menu sends too.
    func onMenuCommand(
        _ name: Notification.Name,
        in document: CueListDocument? = nil,
        perform: @escaping (Notification) -> Void
    ) -> some View {
        modifier(MenuCommandReceiver(name: name, document: document, perform: perform))
    }
}
