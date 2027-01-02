import AppKit
import SwiftUI

private struct CommandDocumentKey: EnvironmentKey {
    static let defaultValue: CueListDocument? = nil
}

extension EnvironmentValues {
    /// The document that menu commands act on in this window. Set by `DocumentView`.
    var commandDocument: CueListDocument? {
        get { self[CommandDocumentKey.self] }
        set { self[CommandDocumentKey.self] = newValue }
    }
}

extension WindowScope {

    private static let documentKey = "document"

    /// A command from a control inside a window. It names its document, because a
    /// right-click or an accessibility press does not bring the window to the front.
    static func command(
        _ name: Notification.Name,
        itemID: MediaItem.ID? = nil,
        from document: CueListDocument?
    ) -> Notification {
        Notification(name: name, object: itemID, userInfo: document.map { [documentKey: $0] })
    }

    /// Whether a command is for `document`: the one it names, otherwise the one in front.
    static func shouldHandle(
        _ command: Notification,
        in document: CueListDocument?,
        front: CueListDocument?,
        openWindowCount: Int
    ) -> Bool {
        if let sender = command.userInfo?[documentKey] as? CueListDocument { return sender === document }
        return shouldHandle(
            isFrontmost: front != nil && front === document,
            openWindowCount: openWindowCount
        )
    }
}

private struct MenuCommandReceiver: ViewModifier {

    let name: Notification.Name
    let perform: (Notification) -> Void

    @Environment(\.commandDocument) private var document

    func body(content: Content) -> some View {
        content.onReceive(NotificationCenter.default.publisher(for: name)) { command in
            guard WindowScope.shouldHandle(
                command,
                in: document,
                front: OpenProjects.front,
                openWindowCount: WindowScope.openDocumentCount
            ) else { return }
            perform(command)
        }
    }
}

extension View {
    /// Runs a menu command in the document it is for. Use this and not `onReceive`:
    /// the notification reaches every open document (#889).
    func onMenuCommand(_ name: Notification.Name, perform: @escaping (Notification) -> Void) -> some View {
        modifier(MenuCommandReceiver(name: name, perform: perform))
    }

    /// Makes this window's document the one that menu commands act on, from when its
    /// window or its Mini Player takes the keyboard until another document's does.
    /// Settings or a monitor window in front change nothing.
    func receivesMenuCommands(for view: DocumentView) -> some View {
        // Reverting can give the window another document.
        onChange(of: view.isMainWindowKey ? ObjectIdentifier(view.document) : nil) { _, inFront in
            if inFront != nil { OpenProjects.front = view.document }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { _ in
            if view.miniController.isKeyMiniPanel { OpenProjects.front = view.document }
        }
        .environment(\.commandDocument, view.document)
    }
}
