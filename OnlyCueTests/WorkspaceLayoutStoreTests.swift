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

    // MARK: - Fresh state

    func test_freshLaunch_holdsOnlyTheBuiltInDefault() {
        let store = makeStore()
        XCTAssertEqual(store.state.presets, [.default])
        XCTAssertNil(store.state.selectedName)
        XCTAssertEqual(store.state.mostRecentLayout, .default)
    }

    func test_corruptData_fallsBackToDefaultWithNoError() {
        defaults.set(Data("not json".utf8), forKey: WorkspaceLayoutStore.storageKey)
        let store = makeStore()
        XCTAssertEqual(store.state.presets, [.default])
        XCTAssertNil(store.state.selectedName)
    }

    /// The previous version's data stays where it was, so going back still works.
    func test_workspacesFromThePreviousVersion_areReadAndLeftAlone() throws {
        let old = Data("""
        {"presets": [{"name": "Default", "layoutsByMode": {}}, {"name": "Focus", "layoutsByMode": {}}],
         "selectedName": "Focus", "mostRecentLayout": {"name": "Focus", "layoutsByMode": {}}}
        """.utf8)
        defaults.set(old, forKey: WorkspaceLayoutStore.legacyStorageKey)

        let store = makeStore()
        XCTAssertEqual(store.state.presets.map(\.name), ["Default", "Focus"])
        XCTAssertEqual(store.state.selectedName, "Focus")

        store.delete("Focus")
        XCTAssertEqual(makeStore().state.presets.map(\.name), ["Default"], "the new copy wins once there is one")
        XCTAssertEqual(defaults.data(forKey: WorkspaceLayoutStore.legacyStorageKey), old)
    }

    // MARK: - Save / select

    func test_save_addsThePresetAndSelectsIt() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        focus[.lyric] = withoutMedia
        store.save(focus)

        XCTAssertEqual(store.state.presets.map(\.name), ["Default", "Focus"])
        XCTAssertEqual(store.state.selectedName, "Focus")
    }

    func test_save_persistsAcrossStoreInstances() {
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        focus[.show] = withoutMedia
        makeStore().save(focus)

        let reloaded = makeStore()
        XCTAssertEqual(reloaded.state.presets.count, 2)
        XCTAssertEqual(reloaded.state.presets[1][.show], withoutMedia)
        XCTAssertEqual(reloaded.state.selectedName, "Focus")
    }

    func test_save_withAnExistingName_replacesRatherThanDuplicates() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        store.save(focus)
        focus[.cue] = withoutMedia
        store.save(focus)

        XCTAssertEqual(store.state.presets.map(\.name), ["Default", "Focus"])
        XCTAssertEqual(store.state.presets[1][.cue], withoutMedia)
    }

    // MARK: - The built-in preset is protected

    func test_delete_refusesTheBuiltInDefault() {
        let store = makeStore()
        store.delete(WorkspaceLayout.defaultName)
        XCTAssertEqual(store.state.presets, [.default])
    }

    func test_overwrite_refusesTheBuiltInDefault() {
        let store = makeStore()
        var changed = WorkspaceLayout.default
        changed[.cue] = withoutMedia
        store.overwrite(name: WorkspaceLayout.defaultName, with: changed)
        XCTAssertEqual(store.state.presets, [.default])
    }

    func test_rename_refusesTheBuiltInDefault() {
        let store = makeStore()
        store.rename(WorkspaceLayout.defaultName, to: "Mine")
        XCTAssertEqual(store.state.presets.map(\.name), ["Default"])
    }

    // MARK: - Rename / delete

    func test_rename_movesThePresetAndFollowsTheSelection() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        store.save(focus)
        store.rename("Focus", to: "Tight")

        XCTAssertEqual(store.state.presets.map(\.name), ["Default", "Tight"])
        XCTAssertEqual(store.state.selectedName, "Tight")
    }

    func test_rename_toAnExistingName_isRefused() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        store.save(focus)
        var wide = WorkspaceLayout.default
        wide.name = "Wide"
        store.save(wide)

        store.rename("Focus", to: "Wide")
        XCTAssertEqual(store.state.presets.map(\.name), ["Default", "Focus", "Wide"])
    }

    func test_delete_removesThePresetAndClearsTheSelection() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        store.save(focus)
        store.delete("Focus")

        XCTAssertEqual(store.state.presets, [.default])
        XCTAssertNil(store.state.selectedName)
    }

    // MARK: - Live layout

    func test_recordLiveLayout_doesNotTouchTheSelectedPreset() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        store.save(focus)

        var dragged = focus
        dragged[.cue] = withoutMedia
        store.recordLiveLayout(dragged)

        XCTAssertEqual(store.state.mostRecentLayout[.cue], withoutMedia)
        XCTAssertEqual(store.state.presets[1], focus, "changing the window must not rewrite the workspace")
        XCTAssertEqual(store.state.selectedName, "Focus")
    }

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

    // MARK: - Reset

    /// Resetting is about the window's arrangement. Deleting a saved workspace
    /// has its own command, so a reset must never do it (#873).
    func test_resetToDefault_keepsSavedPresets() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        focus[.cue] = withoutMedia
        store.save(focus)
        store.resetToDefault()

        XCTAssertEqual(store.state.presets, [.default, focus])
        XCTAssertEqual(makeStore().state.presets, [.default, focus], "the saved copy must survive too")
    }

    func test_resetToDefault_selectsDefaultAndItsArrangement() {
        let store = makeStore()
        var focus = WorkspaceLayout.default
        focus.name = "Focus"
        focus[.cue] = withoutMedia
        store.save(focus)
        store.resetToDefault()

        XCTAssertEqual(store.state.selectedName, WorkspaceLayout.defaultName)
        XCTAssertEqual(store.state.mostRecentLayout, .default)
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
