import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct DocumentView: View {

    @ObservedObject var document: CueListDocument
    /// The opened `.cuelist` on disk (the DocumentGroup's
    /// `FileDocumentConfiguration.fileURL`). nil for a never-saved document.
    var documentURL: URL?
    /// Its directory, used to auto-attach bundled media in a sibling `media/` folder (#641).
    var documentDirectory: URL? { documentURL?.deletingLastPathComponent() }
    @State var engine = PlayerEngine()
    @State var showImporter = false
    /// The id of the media item awaiting a relink file selection (#577).
    @State var relinkTarget: MediaItem.ID?
    @State var pendingAlert: DocumentAlert?
    @State var seekTask: Task<Void, Never>?
    @State private var showOverlayAppearance = false
    @State var cueSelection: Set<Cue.ID> = []
    /// The unplaced-lyric-queue cursor — UI working state for placement.
    @State var lyricsCursor = LyricsAuthoringCursor()
    @AppStorage(FirstLaunchFlag.key) var didShowFirstLaunch = false
    @AppStorage(NotesOverlayPreferences.storageKey) var overlayPrefsData = NotesOverlayPreferences.defaultEncoded
    @AppStorage("pauseAtEachCue") var pauseAtEachCue = false
    /// The editor mode — per-window working state, restored across relaunch.
    @SceneStorage("onlycue.editorMode") var editorModeRaw = EditorMode.cue.rawValue
    @SceneStorage("onlycue.showGoTypeID") var showGoTypeIDRaw = ""
    @State var miniController = MiniPlayerController()
    @State var miniContext = MiniPlayerContext()
    /// TRUE when THIS document's own main window currently holds key. (Named for
    /// its true meaning — it does not track the Mini Player panel; the panel is
    /// non-activating and never becomes key.) Published by `FrontmostWindowGate`
    /// and used to scope broadcast notifications to the frontmost document.
    @State var isMainWindowKey = false
    @AppStorage("onlycue.miniPlayerVisible") var miniPlayerVisible = false
    @State var miniKeyMonitor: Any?
    @State var isMainWindowCollapsed = false
    @State var documentWindow: NSWindow?
    @State var seekBox = SeekTaskBox()
    /// Where this window's modules are, per editor mode. Restored on relaunch,
    /// and separate for each open document. Use `currentArrangement`.
    @SceneStorage("onlycue.workspaceLayout") var liveLayoutData = ""
    @State var liveLayoutMemo = WorkspaceLayoutMemo()
    /// The space the modules have, for working out where a module fits.
    @State var workspaceSize = CGSize.zero
    /// Shared waveform zoom/scroll — waveform + LTC strip stay collinear (#669).
    @State var waveformZoom = WaveformZoomController()
    @ObservedObject var keymapStore = KeymapStore.shared
    /// Drives the main-view LTC strip's visibility — it appears whenever LTC
    /// routing is enabled. Observing the singleton here means flipping the
    /// switch in Preferences updates the strip in real time.
    @ObservedObject var ltcRoutingStore = LTCRoutingStore.shared
    // Observed so the rate interlock re-reads when MTC is toggled (#794).
    @ObservedObject var mtcOutputStore = MTCOutputStore.shared
    @Environment(\.undoManager) var undoManager
    /// True while an inline cue field (name/number/fade) is being edited, so the
    /// bare arrow-key transport/step shortcuts yield to the text field (#573).
    @FocusedValue(\.editingCueField) private var editingCueField

    /// Whether an inline cue field is currently being edited.
    var isEditingCueField: Bool { InlineEditGate.isEditing(editingCueField) }

    func shortcut(_ action: KeymapAction) -> KeyboardShortcut {
        keymapStore.keymap.chord(for: action).keyboardShortcut
            ?? Keymap.default.chord(for: action).keyboardShortcut
            ?? KeyboardShortcut(KeyEquivalent("/"), modifiers: .command)
    }

    var editorMode: EditorMode { EditorMode(rawValue: editorModeRaw) ?? .cue }

    var body: some View {
        mainPane
            .toolbar { modeSwitcher }
            // Figma 318:1236: the titlebar subtitle is the editor mode, not the
            // active media item name.
            .navigationSubtitle("\(editorMode.title) Mode")
            .sheet(isPresented: firstLaunchBinding) {
                FirstLaunchSheet { didShowFirstLaunch = true }
            }
            .task(id: document.model.activeItemID) { await reloadActive() }
            .stripedTimecodeReader(item: document.model.activeItem, document: document)
            .onChange(of: document.model.activeItemID) { _, _ in
                // The new item's cues don't contain the old selection, so keeping it
                // would leave a selection nothing on screen shows.
                cueSelection = []
            }
            .onChange(of: engine.currentTime) { oldValue, newValue in
                handlePauseAtEachCue(from: oldValue, to: newValue)
            }
            .resignFirstResponderOnOutsideClick()
            .onReceive(NotificationCenter.default.publisher(for: .editNotesOverlayAppearance)) { _ in
                showOverlayAppearance = true
            }
            .sheet(isPresented: $showOverlayAppearance) {
                NotesOverlayPreferencesSheet(prefs: overlayPrefsBinding)
            }
            .manageTypesSheet(document: document)
            .timecodeSettingsSheet(document: document)
            .onReceive(NotificationCenter.default.publisher(for: .editorModeChangeRequested)) { note in
                guard WindowScope.shouldHandle(isFrontmost: isMainWindowKey, openWindowCount: WindowScope.openDocumentCount)
                else { return }
                if let mode = note.object as? EditorMode { editorModeRaw = mode.rawValue }
            }
            .onReceive(NotificationCenter.default.publisher(for: .setPlaybackModeRequested)) { note in
                guard WindowScope.shouldHandle(isFrontmost: isMainWindowKey, openWindowCount: WindowScope.openDocumentCount)
                else { return }
                if let mode = note.object as? PlaybackMode {
                    CueCommands.setPlaybackMode(mode, document: document, undoManager: undoManager)
                }
            }
            .focusedSceneValue(\.currentPlaybackMode, document.model.playbackMode)
            .onReceive(engine.mediaDidReachEnd) { _ in
                handleMediaDidReachEnd()
            }
            .exportSheet(model: document.model, pendingErrorMessage: pendingAlertMessageBinding)
            .ma2PushSheet(document: document, undoManager: undoManager)
            .ma2PluginExport(document: document, undoManager: undoManager)
            .oscServerHost(engine: engine, document: document, undoManager: undoManager, editorMode: editorMode, showGoTypeID: showGoTypeID)
            .midiInputHost(engine: engine, document: document, undoManager: undoManager, editorMode: editorMode, showGoTypeID: showGoTypeID)
            .ltcOutput(engine: engine, document: document)
            .mtcOutput(engine: engine, document: document)
            .environment(\.projectFramerate, document.model.timecodeSettings.framerate)
            .selectedCueActions(for: self)
            .workspaceHosted(for: self)
            .miniPlayerHosted(for: self)
    }

    /// The modules, plus everything that has to work whichever of them are on
    /// screen: shortcuts, menu commands, file drops and alerts.
    private var mainPane: some View {
        workspace
            // Invisible keyboard-shortcut hosts, kept out of the layout (#514).
            .background {
                ZStack {
                    transportShortcuts
                    digitShortcuts
                    deleteCuesShortcut
                    lyricTapAlongShortcut
                    PlayheadStepShortcuts(
                        onStepPrev: { stepPlayhead(.previous) },
                        onStepNext: { stepPlayhead(.next) },
                        isEnabled: InlineEditGate.stepShortcutsEnabled(
                            hasActiveItem: document.model.activeItem != nil,
                            isEditingCueField: isEditingCueField
                        ),
                        shortcutFor: shortcut
                    )
                    PlaybackRateShortcuts(
                        engine: engine,
                        timecodeOutputEnabled: TimecodeOutputInterlock.isEngagedNow,
                        shortcutFor: shortcut
                    )
                    ShowGoShortcut(
                        onGo: { performGo() },
                        isEnabled: editorMode == .show && document.model.activeItem != nil
                    )
                    DocumentWindowAccessor(
                        onResolve: { documentWindow = $0 },
                        shouldCollapseOnClose: {
                            MiniPlayerCollapse.onMainWindowClose(miniVisible: miniController.isVisible) == .collapseToMini
                        },
                        onCollapse: { collapseMainWindow() }
                    )
                    .frame(width: 0, height: 0)
                }
                .frame(width: 0, height: 0)
            }
            .fileImporter(
                isPresented: $showImporter,
                allowedContentTypes: MediaImporter.allowedContentTypes,
                allowsMultipleSelection: true,
                onCompletion: handlePickerResult
            )
            // Relink uses an AppKit NSOpenPanel (not a second .fileImporter): two
            // SwiftUI importers on one view are unreliable, and the dismissal
            // binding raced the completion handler so relink silently no-op'd
            // (#583). The panel is driven off `relinkTarget`.
            .onChange(of: relinkTarget) { _, newValue in
                guard let itemID = newValue else { return }
                // Defer so the "Missing media" alert finishes dismissing before the
                // open panel runs — a nested modal started inside the alert-dismiss
                // transaction never becomes key and the panel never appears (#587).
                DispatchQueue.main.async { presentRelinkPanel(itemID: itemID) }
            }
            .dropDestination(for: URL.self) { urls, _ in importURLs(urls) }
            .alert(item: $pendingAlert, content: alertContent)
            .onReceive(NotificationCenter.default.publisher(for: .importMediaRequested)) { _ in
                // Every open document hears this, whichever one the menu item was
                // enabled for (#889).
                if !editorMode.isReadOnly { showImporter = true }
            }
            .playbackRateBindings(engine: engine, timecodeOutputEnabled: TimecodeOutputInterlock.isEngagedNow)
            .templateMenuReceiver(
                document: document,
                pendingErrorMessage: pendingAlertMessageBinding,
                undoManager: undoManager
            )
            .cueTransferMenuReceiver(document: document, undoManager: undoManager)
            .registeredAsOpenProject(document, directory: documentDirectory, window: documentWindow)
            .bundleExportMenuReceiver(document: document, documentURL: documentURL)
            .potPlayerExportMenuReceiver(document: document, documentURL: documentURL)
    }

    private func alertContent(_ alert: DocumentAlert) -> Alert {
        switch alert {
        case .unsupported(let message):
            return Alert(
                title: Text("Unsupported file"),
                message: Text(message),
                dismissButton: .default(Text("OK"))
            )
        case let .relink(itemID, displayName):
            return Alert(
                title: Text("Missing media"),
                message: Text("\(displayName) couldn't be opened from its saved location."),
                primaryButton: .default(Text("Relink media…")) { relinkTarget = itemID },
                secondaryButton: .cancel(Text("Continue without media"))
            )
        }
    }

    private func reloadActive() async {
        guard document.model.activeItemID != nil else {
            await engine.unload()
            return
        }
        do {
            try await MediaImporter.loadActive(into: document, engine: engine, documentDirectory: documentDirectory)
        } catch {
            guard let item = document.model.activeItem else { return }
            pendingAlert = .relink(itemID: item.id, displayName: item.media.displayName)
        }
    }

}

/// Playhead / cue-creation actions. Split into an extension so the main
/// `DocumentView` body stays under the SwiftLint `type_body_length` cap.
extension DocumentView {

    /// Hidden `T`-key shortcut that stamps the next queued lyric line at the
    /// playhead — tap-along placement. Enabled only in Lyric mode.
    fileprivate var lyricTapAlongShortcut: some View {
        Button("Stamp Lyric Line") { stampLyricAtPlayhead() }
            .keyboardShortcut("t", modifiers: [])
            .frame(width: 0, height: 0)
            .opacity(0)
            .accessibilityHidden(true)
            .disabled(editorMode != .lyric || document.model.activeItem == nil)
    }

    /// Places the resolved cursor line at the current playhead and advances the
    /// cursor to the next unplaced line.
    fileprivate func stampLyricAtPlayhead() {
        guard let item = document.model.activeItem,
              let targetID = lyricsCursor.resolvedCursorID(unplaced: item.lyrics.unplacedLines)
        else { return }
        CueCommands.placeLyricLine(
            id: targetID,
            atMediaTime: engine.currentTime,
            itemID: item.id,
            document: document,
            undoManager: undoManager
        )
        lyricsCursor.advance(
            afterPlacing: targetID,
            remainingUnplaced: document.model.activeItem?.lyrics.unplacedLines ?? []
        )
    }

    func triggerHotkey(_ digit: Int) {
        guard canCreateCue else { return } // no cue creation in Show mode (#592)
        guard let type = document.model.cuePointType(forHotkey: digit) else { return }
        CueCommands.addCueAtPlayhead(
            time: engine.currentTime,
            typeID: type.id,
            document: document,
            undoManager: undoManager
        )
    }

}

enum DocumentAlert: Identifiable {
    case unsupported(String)
    case relink(itemID: MediaItem.ID, displayName: String)

    var id: String {
        switch self {
        case .unsupported(let message): "unsupported:\(message)"
        case let .relink(itemID, _): "relink:\(itemID.uuidString)"
        }
    }
}
