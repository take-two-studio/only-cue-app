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

/// A command for one open document. Notifications reach every document, so each command
/// names the one it is for.
@MainActor
enum MenuCommand {

    private static let documentKey = "document"

    /// From the menu bar, a command is for the project in front. It is chosen here, once:
    /// a command can show a save panel, and another project can be in front after that.
    static func send(_ name: Notification.Name, object: Any? = nil) {
        send(name, object: object, to: OpenProjects.front)
    }

    /// From a control inside a window, a command is for that window's document: a
    /// right-click or an accessibility press does not bring the window to the front.
    static func send(_ name: Notification.Name, object: Any? = nil, to document: CueListDocument?) {
        guard let document else { return NSSound.beep() }
        NotificationCenter.default.post(name: name, object: object, userInfo: [documentKey: document])
    }

    static func isFor(_ document: CueListDocument?, _ command: Notification) -> Bool {
        guard let document else { return false }
        return command.userInfo?[documentKey] as? CueListDocument === document
    }
}

private struct MenuCommandReceiver: ViewModifier {

    let name: Notification.Name
    let perform: (Notification) -> Void

    @Environment(\.commandDocument) private var document

    func body(content: Content) -> some View {
        content.onReceive(NotificationCenter.default.publisher(for: name)) { command in
            if MenuCommand.isFor(document, command) { perform(command) }
        }
    }
}

extension View {
    /// Runs what `MenuCommand.send` sends to this window's document (#889).
    func onMenuCommand(_ name: Notification.Name, perform: @escaping (Notification) -> Void) -> some View {
        modifier(MenuCommandReceiver(name: name, perform: perform))
    }
}
