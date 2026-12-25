import XCTest

/// Phase-A workspace behaviour that is only observable through the running
/// window: the inspector's collapse toggle and the View ▸ Workspace submenu.
/// Divider *dragging* is exercised by hand (the spec's outstanding manual
/// check) — a synthetic drag on a 1pt hit area is flaky enough to be worse
/// than no coverage.
final class WorkspaceLayoutUITests: OnlyCueUITestCase {

    private func element(_ app: XCUIApplication, _ identifier: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: identifier).firstMatch
    }

    /// Scenario: Hiding the inspector
    ///   Given the inspector is visible
    ///   When the designer presses ⌥⌘I
    ///   Then the inspector is removed from the layout
    ///   And pressing ⌥⌘I again restores it
    func test_optionCommandI_togglesTheInspector() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)

        let inspector = element(app, "cueListPane")
        XCTAssertTrue(
            inspector.waitForExistence(timeout: 15),
            "the cue-list inspector should be visible on a seeded document"
        )

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(
            waitForDisappearance(of: inspector, timeout: 5),
            "⌥⌘I should hide the inspector"
        )

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(
            inspector.waitForExistence(timeout: 5),
            "⌥⌘I should restore the inspector"
        )
    }

    /// Scenario: Cue shortcuts do not depend on the cue list being visible (#874)
    ///   Given a selected cue
    ///   And the cue list is hidden
    ///   When the designer chooses Duplicate at Playhead
    ///   Then the cue is duplicated
    func test_cueCommands_workWithTheCueListHidden() throws {
        let app = launchApp(seed: .threeCuesAt2And12And24)
        let markers = app.descendants(matching: .any)
            .matching(NSPredicate(format: "identifier BEGINSWITH 'cueMarker-'"))
        XCTAssertTrue(markers.firstMatch.waitForExistence(timeout: 15))
        XCTAssertEqual(markers.count, 3)

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(waitForDisappearance(of: element(app, "cueListPane"), timeout: 5))
        markers.element(boundBy: 1).click()
        app.menuBars.menuBarItems["Cue"].click()
        app.menuItems["Duplicate at Playhead"].click()

        let grew = expectation(for: NSPredicate(format: "count == 4"), evaluatedWith: markers)
        XCTAssertEqual(XCTWaiter().wait(for: [grew], timeout: 5), .completed)
    }

    /// The divider is present and exposes its width to accessibility, so a
    /// VoiceOver user can tell how wide the inspector is.
    func test_inspectorDivider_isExposedToAccessibility() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let divider = element(app, "inspectorDivider")
        XCTAssertTrue(divider.waitForExistence(timeout: 15))
        XCTAssertFalse(divider.label.isEmpty, "the divider needs an accessibility label")
    }

    private func waitForDisappearance(of element: XCUIElement, timeout: TimeInterval) -> Bool {
        let gone = expectation(for: NSPredicate(format: "exists == false"), evaluatedWith: element)
        return XCTWaiter().wait(for: [gone], timeout: timeout) == .completed
    }
}

extension WorkspaceLayoutUITests {

    /// Scenario: the Workspace submenu is reachable and lists the built-in
    /// Default preset with the lifecycle commands.
    func test_viewMenu_exposesTheWorkspaceSubmenu() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        XCTAssertTrue(app.staticTexts["currentTimeReadout"].waitForExistence(timeout: 10))

        let viewMenu = app.menuBars.menuBarItems["View"]
        XCTAssertTrue(viewMenu.waitForExistence(timeout: 5))
        viewMenu.click()

        let workspace = app.menuBars.menuItems["Workspace"]
        XCTAssertTrue(workspace.waitForExistence(timeout: 5), "View ▸ Workspace should exist")
        workspace.hover()

        XCTAssertTrue(app.menuBars.menuItems["Default"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.menuBars.menuItems["Save Current Layout As…"].exists)
        XCTAssertTrue(app.menuBars.menuItems["Manage Workspaces…"].exists)
        XCTAssertTrue(app.menuBars.menuItems["Reset to Default"].exists)

        // Close the menu so the app terminates cleanly.
        app.typeKey(.escape, modifierFlags: [])
    }
}
