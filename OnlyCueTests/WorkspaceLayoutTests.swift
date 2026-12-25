import XCTest
@testable import OnlyCue

final class WorkspaceLayoutTests: XCTestCase {

    private func decode(_ json: String) throws -> WorkspaceLayout {
        try JSONDecoder().decode(WorkspaceLayout.self, from: Data(json.utf8))
    }

    private func withoutMedia(_ mode: EditorMode) throws -> ModuleArrangement {
        try XCTUnwrap(ModuleArrangement.standard(for: mode).hiding(.media))
    }

    func test_default_isTheStandardArrangementInEveryMode() {
        for mode in EditorMode.allCases {
            XCTAssertEqual(WorkspaceLayout.default[mode], .standard(for: mode))
        }
    }

    func test_subscript_storesPerMode() throws {
        var workspace = WorkspaceLayout.default
        workspace[.lyric] = try withoutMedia(.lyric)
        XCTAssertFalse(workspace[.lyric].visible.contains(.media))
        XCTAssertTrue(workspace[.cue].visible.contains(.media))
    }

    /// Scenario: Applying to every mode
    func test_usingOneModesArrangement_forEveryMode() throws {
        var workspace = WorkspaceLayout(name: "Focus")
        workspace[.cue] = try withoutMedia(.cue)
        let applied = workspace.usingEverywhere(.cue)
        for mode in EditorMode.allCases {
            XCTAssertEqual(applied[mode], workspace[.cue])
        }
        XCTAssertEqual(applied.name, "Focus")
    }

    func test_storage_roundTrips() throws {
        var workspace = WorkspaceLayout(name: "Focus")
        workspace[.show] = try withoutMedia(.show)
        let data = try JSONEncoder().encode(workspace)
        XCTAssertEqual(try JSONDecoder().decode(WorkspaceLayout.self, from: data), workspace)
    }

    /// Modules may get windows of their own later, so there is a list from the
    /// start.
    func test_storage_isAListOfWindowsWithReadableModes() throws {
        let object = try JSONSerialization.jsonObject(with: JSONEncoder().encode(WorkspaceLayout.default))
        let windows = try XCTUnwrap((object as? [String: Any])?["windows"] as? [[String: Any]])
        XCTAssertEqual(windows.count, 1)
        let modes = try XCTUnwrap(windows[0]["modes"] as? [String: Any])
        XCTAssertEqual(Set(modes.keys), ["cue", "lyric", "show"])
    }

    /// Scenario: Saved workspaces are carried over
    ///   Given a workspace saved by the previous version with a 300 pt sidebar
    ///     and a hidden inspector
    ///   When it is loaded
    ///   Then the media module is 300 pt wide and the cue list is hidden
    func test_aWorkspaceFromThePreviousVersion_isConverted() throws {
        let workspace = try decode("""
        {"name": "Focus", "layoutsByMode": {"cue": {
            "sidebarWidth": 300, "isSidebarCollapsed": false,
            "inspectorWidth": 400, "isInspectorCollapsed": true
        }}}
        """)
        XCTAssertEqual(workspace.name, "Focus")
        let groups = workspace[.cue].frames(in: CGSize(width: 1280, height: 760)).groups
        XCTAssertEqual(groups.first { $0.front == .media }?.frame.width, 300)
        XCTAssertFalse(workspace[.cue].visible.contains(.cues))
        XCTAssertEqual(workspace[.show], .standard(for: .show), "a mode it didn't store gets the standard one")
    }

    func test_aModeThisVersionCanNotDraw_fallsBackWithoutLosingTheOthers() throws {
        var focus = WorkspaceLayout(name: "Focus")
        focus[.show] = try withoutMedia(.show)
        let data = try JSONEncoder().encode(focus)
        var object = try XCTUnwrap(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        var windows = try XCTUnwrap(object["windows"] as? [[String: Any]])
        var modes = try XCTUnwrap(windows[0]["modes"] as? [String: Any])
        modes["cue"] = ["layout": ["tabs": ["modules": ["hologram"], "front": "hologram"]], "hidden": []]
        windows[0]["modes"] = modes
        object["windows"] = windows

        let decoded = try JSONDecoder().decode(
            WorkspaceLayout.self,
            from: JSONSerialization.data(withJSONObject: object)
        )
        XCTAssertEqual(decoded[.cue], .standard(for: .cue))
        XCTAssertEqual(decoded[.show], focus[.show])
    }
}
