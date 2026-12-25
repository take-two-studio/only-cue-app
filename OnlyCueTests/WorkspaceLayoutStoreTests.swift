import XCTest
@testable import OnlyCue

@MainActor
final class WorkspaceLayoutStoreTests: XCTestCase {

    private let suiteName = "com.chienchuanw.OnlyCue.workspaceLayoutStoreTests"
    private var defaults: UserDefaults!

    override func setUpWithError() throws {
        try super.setUpWithError()
        defaults = try XCTUnwrap(UserDefaults(suiteName: suiteName))
        defaults.removePersistentDomain(forName: suiteName)
    }

    override func tearDownWithError() throws {
        defaults.removePersistentDomain(forName: suiteName)
        defaults = nil
        try super.tearDownWithError()
    }

    /// Any arrangement other than the default.
    private let withoutMedia = ModuleArrangement(ModuleArrangement.standard(for: .cue).layout, hidden: [.media])

    private func makeStore() -> WorkspaceLayoutStore {
        WorkspaceLayoutStore(defaults: defaults)
    }

    /// Saves a workspace called "Focus" that has no media module in Cue mode.
    private func saveFocus(in store: WorkspaceLayoutStore) -> WorkspaceLayout {
        let focus = WorkspaceLayout(name: "Focus", arrangements: [.cue: withoutMedia])
        store.save(focus)
        return focus
    }

    private func rearranged(_ workspace: WorkspaceLayout) -> WorkspaceLayout {
        var copy = workspace
        copy[.show] = withoutMedia
        return copy
    }

    // MARK: - Fresh state

    func test_freshLaunch_holdsOnlyTheBuiltIns() {
        let store = makeStore()
        XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns)
        XCTAssertEqual(store.state.mostRecentLayout, .default)
    }

    func test_corruptData_fallsBackToDefaultWithNoError() {
        defaults.set(Data("not json".utf8), forKey: WorkspaceLayoutStore.storageKey)
        XCTAssertEqual(makeStore().state, .default)
    }

    // MARK: - From the previous version

    private func storeFromPreviousVersion(_ json: String) -> WorkspaceLayoutStore {
        defaults.set(Data(json.utf8), forKey: WorkspaceLayoutStore.legacyStorageKey)
        return makeStore()
    }

    /// The previous version's data stays where it was, so going back still works.
    func test_workspacesFromThePreviousVersion_areReadAndLeftAlone() throws {
        let store = storeFromPreviousVersion("""
        {"presets": [{"name": "Default", "layoutsByMode": {}}, {"name": "Focus", "layoutsByMode": {}}],
         "selectedName": "Focus", "mostRecentLayout": {"name": "Focus", "layoutsByMode": {}}}
        """)
        let old = defaults.data(forKey: WorkspaceLayoutStore.legacyStorageKey)
        XCTAssertNotNil(store.state.saved("Focus"))

        store.delete("Focus")
        XCTAssertNil(makeStore().state.saved("Focus"), "the new copy wins once there is one")
        XCTAssertEqual(defaults.data(forKey: WorkspaceLayoutStore.legacyStorageKey), old)
    }

    /// The window could differ from the selected workspace, and nothing kept the
    /// difference. It becomes that workspace's remembered change.
    func test_theArrangementFromThePreviousVersion_belongsToItsWorkspace() throws {
        let state = storeFromPreviousVersion("""
        {"presets": [{"name": "Focus", "layoutsByMode": {}}], "selectedName": "Focus",
         "mostRecentLayout": {"name": "Default", "layoutsByMode": {"cue": {
            "sidebarWidth": 300, "isSidebarCollapsed": true, "inspectorWidth": 360, "isInspectorCollapsed": false}}}}
        """).state
        XCTAssertEqual(state.mostRecentLayout.name, "Focus")
        XCTAssertFalse(state.mostRecentLayout[.cue].visible.contains(.media))
        XCTAssertEqual(state.latest("Focus"), state.mostRecentLayout)
        XCTAssertEqual(state.saved("Focus")?[.cue].visible.contains(.media), true)
    }

    func test_aWorkspaceNamedLikeTheNewBuiltIn_isKeptUnderAnotherName() {
        let state = storeFromPreviousVersion("""
        {"presets": [{"name": "Full-Width Waveform", "layoutsByMode": {}}],
         "selectedName": "Full-Width Waveform", "mostRecentLayout": {"name": "Default", "layoutsByMode": {}}}
        """).state
        XCTAssertEqual(state.presets.map(\.name), ["Default", "Full-Width Waveform", "Full-Width Waveform 2"])
        XCTAssertEqual(state.mostRecentLayout.name, "Full-Width Waveform 2", "the window was using the user's own")
        XCTAssertTrue(state.changed.isEmpty)
    }

    /// The previous version did not update the name kept in the window when the
    /// user saved or renamed a workspace, so that name can't be trusted.
    func test_aWindowFromThePreviousVersion_joinsTheWorkspaceThatWasSelected() throws {
        let state = storeFromPreviousVersion("""
        {"presets": [{"name": "Focus", "layoutsByMode": {}}], "selectedName": "Focus",
         "mostRecentLayout": {"name": "Default", "layoutsByMode": {}}}
        """).state
        let window = #"{"name": "Default", "layoutsByMode": {}}"#
        XCTAssertEqual(state.startingLayout(forWindowStoring: window)?.name, "Focus")
    }

    /// With two windows open, only one of them used the selected workspace.
    func test_aWindowFromThePreviousVersion_thatStillMatchesItsWorkspace_staysInIt() {
        let narrow = """
        {"cue": {"sidebarWidth": 300, "isSidebarCollapsed": true, "inspectorWidth": 400, "isInspectorCollapsed": false}}
        """
        let focus = #"{"name": "Focus", "layoutsByMode": \#(narrow)}"#
        let state = storeFromPreviousVersion("""
        {"presets": [\(focus)], "selectedName": "Default",
         "mostRecentLayout": {"name": "Default", "layoutsByMode": {}}}
        """).state
        XCTAssertEqual(state.startingLayout(forWindowStoring: focus)?.name, "Focus")
    }

    func test_aWindowFromThisVersion_keepsItsOwnWorkspace() throws {
        let store = makeStore()
        let focus = saveFocus(in: store)
        store.recordLiveLayout(.default)
        let window = try XCTUnwrap(String(bytes: JSONEncoder().encode(focus), encoding: .utf8))
        XCTAssertNil(store.state.startingLayout(forWindowStoring: window), "nothing to correct")
        XCTAssertEqual(store.state.startingLayout(forWindowStoring: ""), .default, "a new window follows the last one")
    }

    // MARK: - Save

    func test_save_addsTheWorkspaceAndMakesItCurrent() {
        let store = makeStore()
        let focus = saveFocus(in: store)
        XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns + [focus])
        XCTAssertEqual(store.state.mostRecentLayout, focus)
        XCTAssertEqual(makeStore().state, store.state, "it is still there after a relaunch")
    }

    func test_save_withAnExistingName_replacesRatherThanDuplicates() {
        let store = makeStore()
        let changed = rearranged(saveFocus(in: store))
        store.save(changed)
        XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns + [changed])
    }

    // MARK: - Remembered changes

    /// Scenario: Changes survive switching
    ///   Given the workspace "Focus" is selected and rearranged
    ///   When the designer switches to Default and back to "Focus"
    ///   Then the rearranged version is shown
    func test_changes_areStillThereAfterSwitchingAwayAndBack() throws {
        let store = makeStore()
        let focus = saveFocus(in: store)
        let changed = rearranged(focus)
        store.recordLiveLayout(changed)
        store.recordLiveLayout(try XCTUnwrap(store.state.latest("Default")))

        XCTAssertEqual(store.state.latest("Focus"), changed)
        XCTAssertEqual(store.state.saved("Focus"), focus, "the saved version is kept next to it")
        XCTAssertEqual(makeStore().state.latest("Focus"), changed)
    }

    /// The other window was rearranged and closed, which this one never saw.
    func test_leavingAnUnchangedWorkspace_keepsWhatAnotherWindowChanged() {
        let store = makeStore()
        store.recordLiveLayout(rearranged(.default))
        XCTAssertNotNil(store.leaving(.default, for: "Full-Width Waveform"))
        XCTAssertEqual(store.state.latest("Default"), rearranged(.default))
    }

    /// A window opens with what another one had changed so far. That is not a
    /// change of its own.
    func test_leavingAWorkspace_keepsWhatAnotherWindowChangedLater() {
        let store = makeStore()
        let copied = rearranged(.default)
        store.recordLiveLayout(copied)
        var later = copied
        later[.lyric] = withoutMedia
        store.recordLiveLayout(later)
        XCTAssertNotNil(store.leaving(copied, for: "Full-Width Waveform"))
        XCTAssertEqual(store.state.latest("Default"), later)
    }

    /// Resetting the workspace in another window forgot this one's arrangement.
    func test_leavingAChangedWorkspace_remembersTheChanges() {
        let store = makeStore()
        XCTAssertNotNil(store.leaving(rearranged(.default), for: "Full-Width Waveform"))
        XCTAssertEqual(store.state.latest("Default"), rearranged(.default))
        XCTAssertNil(store.leaving(.default, for: "Focus"), "there is no such workspace")
    }

    /// Scenario: Going back to the saved version
    ///   When the designer chooses Reset to Saved Layout
    ///   Then "Focus" shows the arrangement it was saved with
    ///   And no other workspace changes
    func test_reset_forgetsOnlyThatWorkspacesChanges() throws {
        let store = makeStore()
        let focus = saveFocus(in: store)
        store.recordLiveLayout(rearranged(.default))
        store.recordLiveLayout(rearranged(focus))
        XCTAssertTrue(store.state.isChanged(rearranged(focus)))

        store.recordLiveLayout(try XCTUnwrap(store.state.saved("Focus")))
        XCTAssertEqual(store.state.latest("Focus"), focus)
        XCTAssertFalse(store.state.isChanged(focus))
        XCTAssertEqual(store.state.latest("Default"), rearranged(.default))
    }

    func test_savingChanges_leavesNothingToReset() {
        let store = makeStore()
        let changed = rearranged(saveFocus(in: store))
        store.recordLiveLayout(changed)
        store.save(changed)
        XCTAssertEqual(store.state.saved("Focus"), changed)
        XCTAssertTrue(store.state.changed.isEmpty)
    }

    func test_aWindowWhoseWorkspaceWasDeleted_doesNotBringItBack() {
        let store = makeStore()
        let focus = saveFocus(in: store)
        store.delete("Focus")
        store.recordLiveLayout(rearranged(focus))
        XCTAssertNil(store.state.latest("Focus"))
        XCTAssertTrue(store.state.changed.isEmpty)
        XCTAssertFalse(store.state.isChanged(rearranged(focus)), "there is nothing to go back to")
    }

    // MARK: - The built-ins are protected

    func test_builtIns_canNotBeDeletedRenamedOrSavedOver() {
        for builtIn in WorkspaceLayout.builtIns {
            let store = makeStore()
            store.delete(builtIn.name)
            store.rename(builtIn.name, to: "Mine")
            store.save(rearranged(builtIn))
            XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns)
        }
    }

    // MARK: - Rename / delete

    func test_rename_takesTheChangesAlongAndTellsOpenWindows() {
        let store = makeStore()
        let changed = rearranged(saveFocus(in: store))
        store.recordLiveLayout(changed)

        let told = expectation(forNotification: .workspaceRenamed, object: nil) { note in
            let rename = note.object as? WorkspaceRename
            return rename?.from == "Focus" && rename?.to == "Tight"
        }
        store.rename("Focus", to: "Tight")
        wait(for: [told], timeout: 1)

        XCTAssertNil(store.state.saved("Focus"))
        XCTAssertEqual(store.state.latest("Tight"), changed.renamed("Tight"))
        XCTAssertEqual(store.state.mostRecentLayout.name, "Tight")
    }

    func test_rename_toAnExistingName_isRefused() {
        let store = makeStore()
        let focus = saveFocus(in: store)
        store.save(focus.renamed("Wide"))
        store.rename("Focus", to: "Wide")
        store.rename("Focus", to: WorkspaceLayout.fullWidthWaveform.name)
        XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns + [focus, focus.renamed("Wide")])
    }

    func test_delete_removesTheWorkspaceAndItsChanges() {
        let store = makeStore()
        store.recordLiveLayout(rearranged(saveFocus(in: store)))
        store.delete("Focus")
        XCTAssertEqual(store.state.presets, WorkspaceLayout.builtIns)
        XCTAssertTrue(store.state.changed.isEmpty)
    }

    func test_afterDeletingTheWorkspaceInUse_newWindowsOpenOnDefault() {
        let store = makeStore()
        let focus = saveFocus(in: store)
        store.recordLiveLayout(rearranged(.default))
        store.recordLiveLayout(focus)
        store.delete("Focus")
        XCTAssertEqual(store.state.mostRecentLayout, rearranged(.default), "as Default was last left")

        store.recordLiveLayout(focus)
        XCTAssertEqual(store.state.mostRecentLayout.name, "Default", "a window still showing Focus doesn't bring it back")
    }

    // MARK: - New windows

    func test_recordLiveLayout_survivesRelaunchSoNewWindowsInheritIt() {
        var dragged = WorkspaceLayout.default
        dragged[.cue] = withoutMedia
        makeStore().recordLiveLayout(dragged)

        XCTAssertEqual(makeStore().state.mostRecentLayout[.cue], withoutMedia)
    }

    func test_recordLiveLayout_withNoChange_doesNotRepersist() throws {
        let counting = try XCTUnwrap(WriteCountingDefaults(suiteName: suiteName))
        counting.removePersistentDomain(forName: suiteName)
        let store = WorkspaceLayoutStore(defaults: counting)

        var dragged = WorkspaceLayout.default
        dragged[.cue] = withoutMedia
        store.recordLiveLayout(dragged)            // real change → persists once
        let writesAfterFirst = counting.setCount
        XCTAssertEqual(writesAfterFirst, 1, "the first change must persist exactly once")

        store.recordLiveLayout(dragged)            // identical state → must NOT write again
        XCTAssertEqual(
            counting.setCount,
            writesAfterFirst,
            "a redundant recordLiveLayout must not repersist (apply's equality guard)"
        )
    }
}

/// Counts `set(_:forKey:)` calls so a test can prove a redundant mutation
/// does NOT re-persist. Byte-equality can't: a deterministic JSON encoder
/// re-emits identical bytes, so only a call count distinguishes
/// "guard fired, no write" from "guard skipped, wrote identical bytes".
private final class WriteCountingDefaults: UserDefaults {
    private(set) var setCount = 0
    override init?(suiteName: String?) { super.init(suiteName: suiteName) }
    override func set(_ value: Any?, forKey defaultName: String) {
        setCount += 1
        super.set(value, forKey: defaultName)
    }
}
