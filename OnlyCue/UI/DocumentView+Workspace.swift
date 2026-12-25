import AppKit
import SwiftUI

/// The window's own arrangement of modules (#714, #876).
extension DocumentView {

    /// A new window starts with how the last one looked.
    var liveLayout: WorkspaceLayout {
        liveLayoutMemo.layout(from: liveLayoutData) ?? WorkspaceLayoutStore.shared.state.mostRecentLayout
    }

    /// The current mode's arrangement. The workspace remembers what it is set to,
    /// next to the version that was saved.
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

    /// Saves this window's arrangement as the workspace `name`, which the window
    /// then uses.
    fileprivate func saveWorkspace(named name: String) {
        let workspace = liveLayout.renamed(name)
        WorkspaceLayoutStore.shared.save(workspace)
        keepLiveLayout(workspace)
    }

    fileprivate func followRename(_ rename: WorkspaceRename) {
        if liveLayout.name == rename.from { keepLiveLayout(liveLayout.renamed(rename.to)) }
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
        WorkspaceLayoutStore.shared.state.startingLayout(forWindowStoring: liveLayoutData).map(keepLiveLayout)
    }

    fileprivate func switchWorkspace(to name: String) {
        let store = WorkspaceLayoutStore.shared
        store.recordLiveLayout(liveLayout)
        store.state.latest(name).map(setLiveLayout)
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
        setLiveLayout(liveLayout.usingEverywhere(editorMode))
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
    /// The name of the workspace the window is using.
    var workspace: String
    /// Whether it was rearranged since it was saved.
    var isChanged: Bool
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

    let workspace: WorkspaceLayout
    let editorMode: EditorMode
    let inFront: Set<ModuleKind>
    let applyWorkspace: (WorkspaceLayout) -> Void
    let switchWorkspace: (String) -> Void
    let saveWorkspace: (String) -> Void
    let followRename: (WorkspaceRename) -> Void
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
            // Here and not in `DocumentView`, because saving changes the store
            // without changing anything the window shows.
            .focusedSceneValue(\.moduleMenu, ModuleMenuState(
                mode: editorMode,
                inFront: inFront,
                workspace: workspace.name,
                isChanged: store.state.isChanged(workspace)
            ))
            .onReceive(NotificationCenter.default.publisher(for: .workspaceSelected)) { note in
                guard handlesNotifications else { return }
                (note.object as? String).map(switchWorkspace)
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceSaveAsRequested)) { _ in
                guard handlesNotifications else { return }
                namePrompt = WorkspaceNamePrompt(kind: .saveAs, initialName: "")
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceSaveChangesRequested)) { _ in
                guard handlesNotifications, store.state.saved(workspace.name) != nil else { return }
                saveWorkspace(workspace.name)
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceRenamed)) { note in
                // Every window, not only the frontmost one.
                (note.object as? WorkspaceRename).map(followRename)
            }
            .onReceive(NotificationCenter.default.publisher(for: .manageWorkspacesRequested)) { _ in
                guard handlesNotifications else { return }
                isManaging = true
            }
            .onReceive(NotificationCenter.default.publisher(for: .workspaceResetRequested)) { _ in
                guard handlesNotifications else { return }
                store.state.saved(workspace.name).map(applyWorkspace)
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
                    saveWorkspace(name)
                }
            }
            .sheet(isPresented: $isManaging) {
                ManageWorkspacesSheet(current: workspace.name)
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
            .modifier(WorkspaceMenuReceiver(
                workspace: view.liveLayout,
                editorMode: view.editorMode,
                inFront: Set(ModuleKind.allCases.filter { arrangement.isInFront($0, without: absent) }),
                applyWorkspace: { view.setLiveLayout($0) },
                switchWorkspace: { view.switchWorkspace(to: $0) },
                saveWorkspace: { view.saveWorkspace(named: $0) },
                followRename: { view.followRename($0) },
                toggleModule: { view.toggleModule($0) },
                applyToAllModes: { view.applyArrangementToAllModes() }
            ))
    }
}
