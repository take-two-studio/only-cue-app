import AppKit
import SwiftUI

/// The window's own arrangement of modules (#714, #876).
extension DocumentView {

    /// A new window starts with how the last one looked.
    var liveLayout: WorkspaceLayout {
        liveLayoutMemo.layout(from: liveLayoutData) ?? WorkspaceLayoutStore.shared.state.mostRecentLayout
    }

    /// The current mode's arrangement. Setting it never changes a saved
    /// workspace.
    var currentArrangement: ModuleArrangement {
        get { liveLayout[editorMode] }
        nonmutating set {
            var workspace = liveLayout
            workspace[editorMode] = newValue
            setLiveLayout(workspace)
        }
    }

    func setLiveLayout(_ workspace: WorkspaceLayout) {
        keepLiveLayout(workspace)
        WorkspaceLayoutStore.shared.recordLiveLayout(workspace)
    }

    private func keepLiveLayout(_ workspace: WorkspaceLayout) {
        guard let data = try? JSONEncoder().encode(workspace),
              let json = String(data: data, encoding: .utf8)
        else { return }
        liveLayoutData = json
    }

    /// Gives a new window a copy of its starting arrangement. Without one, it
    /// would keep following whichever window was changed last.
    fileprivate func adoptStartingLayout() {
        if liveLayoutMemo.layout(from: liveLayoutData) == nil { keepLiveLayout(liveLayout) }
    }

    /// Shows or hides a module in the current mode.
    func toggleModule(_ kind: ModuleKind) {
        let absent = Self.absentModules(for: document.model.activeItem, in: currentArrangement)
        guard let result = currentArrangement.toggling(kind, in: workspaceSize, without: absent) else {
            NSSound.beep()
            return
        }
        currentArrangement = result
    }

    /// Gives every mode the current one's arrangement.
    func applyArrangementToAllModes() {
        let arrangement = currentArrangement
        setLiveLayout(WorkspaceLayout(
            name: liveLayout.name,
            arrangements: Dictionary(uniqueKeysWithValues: EditorMode.allCases.map { ($0, arrangement) })
        ))
    }

    /// Snapshots this window's current arrangement under `name`.
    func captureCurrentWorkspace(named name: String) -> WorkspaceLayout {
        var snapshot = liveLayout
        snapshot.name = name
        return snapshot
    }

    /// The editor mode applies to the whole window, so its switcher is in the
    /// title bar and not in a module that can be hidden.
    @ToolbarContentBuilder var modeSwitcher: some ToolbarContent {
        if #available(macOS 26.0, *) {
            ToolbarItem(placement: .principal) { modeSwitcherControl }
                .sharedBackgroundVisibility(.hidden)
        } else {
            ToolbarItem(placement: .principal) { modeSwitcherControl }
        }
    }

    private var modeSwitcherControl: some View {
        EditorModeSwitcher(mode: editorMode, setMode: { editorModeRaw = $0.rawValue })
    }
}

/// Decodes the window's stored arrangement once per change. The window redraws
/// on every playback tick, which is too often to parse JSON.
final class WorkspaceLayoutMemo {

    private var source = ""
    private var layout: WorkspaceLayout?

    func layout(from json: String) -> WorkspaceLayout? {
        if json != source {
            source = json
            layout = try? JSONDecoder().decode(WorkspaceLayout.self, from: Data(json.utf8))
        }
        return layout
    }
}

/// What the View menu needs to know about the frontmost window.
struct ModuleMenuState: Equatable {
    var mode: EditorMode
    var inFront: Set<ModuleKind>
}

struct ModuleMenuFocusKey: FocusedValueKey {
    typealias Value = ModuleMenuState
}

extension FocusedValues {
    var moduleMenu: ModuleMenuState? {
        get { self[ModuleMenuFocusKey.self] }
        set { self[ModuleMenuFocusKey.self] = newValue }
    }
}

/// Hosts every workspace notification receiver plus the two sheets, so
/// `DocumentView.body` gains one modifier rather than eight.
private struct WorkspaceMenuReceiver: ViewModifier {

    let applyWorkspace: (WorkspaceLayout) -> Void
    let captureCurrentWorkspace: (String) -> WorkspaceLayout
    let selectedWorkspaceName: () -> String?
    let toggleModule: (ModuleKind) -> Void
    let applyToAllModes: () -> Void

    @ObservedObject private var store = WorkspaceLayoutStore.shared
    @State private var namePrompt: WorkspaceNamePrompt?
    @State private var isManaging = false
    @State private var isFrontmost = false

    /// Document windows currently open. `NSApp.windows` includes panels and
    /// the menu-bar window, so filter to those that can be a document.
    private var openDocumentWindowCount: Int {
        NSApp.windows.filter { $0.isVisible && $0.canBecomeMain }.count
    }

    private var handlesNotifications: Bool {
        WindowScope.shouldHandle(
            isFrontmost: isFrontmost,
            openWindowCount: openDocumentWindowCount
        )
    }

    func body(content: Content) -> some View {
        content
            .frontmostWindowGate(isFrontmost: $isFrontmost)
            .onReceive(NotificationCenter.default.publisher(for: .workspaceSelected)) { note in
                guard handlesNotifications else { return }
                guard let name = note.object as? String,
                      let preset = store.state.presets.first(where: { $0.name == name })
                else { return }
                store.select(name)
                applyWorkspace(preset)
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceSaveAsRequested)) { _ in
                guard handlesNotifications else { return }
                namePrompt = WorkspaceNamePrompt(kind: .saveAs, initialName: "")
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceOverwriteRequested)) { _ in
                guard handlesNotifications else { return }
                guard let name = selectedWorkspaceName(), name != WorkspaceLayout.defaultName
                else { return }
                store.overwrite(name: name, with: captureCurrentWorkspace(name))
            }
            .onReceive(NotificationCenter.default.publisher(for: .manageWorkspacesRequested)) { _ in
                guard handlesNotifications else { return }
                isManaging = true
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceResetRequested)) { _ in
                guard handlesNotifications else { return }
                store.resetToDefault()
                applyWorkspace(.default)
            }
            .onReceive(NotificationCenter.default.publisher(for: .toggleModuleRequested)) { note in
                guard handlesNotifications, let kind = note.object as? ModuleKind else { return }
                toggleModule(kind)
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceApplyToAllModesRequested)) { _ in
                guard handlesNotifications else { return }
                applyToAllModes()
            }
            .sheet(item: $namePrompt) { prompt in
                WorkspaceNameSheet(prompt: prompt) { name in
                    store.save(captureCurrentWorkspace(name))
                }
            }
            .sheet(isPresented: $isManaging) {
                ManageWorkspacesSheet()
            }
    }
}

extension View {

    /// Sizes the window for `view`'s arrangement and connects the View menu's
    /// workspace commands to it.
    func workspaceHosted(for view: DocumentView) -> some View {
        let arrangement = view.currentArrangement
        let absent = DocumentView.absentModules(for: view.document.model.activeItem, in: arrangement)
        let minimum = arrangement.minimumSize
        return self
            // The window takes its minimum size from this. The floors leave room
            // for the title bar when only a small module is showing.
            .frame(
                minWidth: max(minimum.width, 560),
                maxWidth: .infinity,
                minHeight: max(minimum.height, 320),
                maxHeight: .infinity
            )
            .background {
                GeometryReader { proxy in
                    Color.clear
                        .onChange(of: proxy.size, initial: true) { _, size in view.workspaceSize = size }
                }
            }
            .onAppear { view.adoptStartingLayout() }
            .focusedSceneValue(\.moduleMenu, ModuleMenuState(
                mode: view.editorMode,
                inFront: Set(ModuleKind.allCases.filter { arrangement.isInFront($0, without: absent) })
            ))
            .modifier(WorkspaceMenuReceiver(
                applyWorkspace: { view.setLiveLayout($0) },
                captureCurrentWorkspace: { view.captureCurrentWorkspace(named: $0) },
                selectedWorkspaceName: { WorkspaceLayoutStore.shared.state.selectedName },
                toggleModule: { view.toggleModule($0) },
                applyToAllModes: { view.applyArrangementToAllModes() }
            ))
    }
}
