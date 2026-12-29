import XCTest

/// #852 — Delete removes the selected cues however they were selected. The cue
/// list never takes the keyboard on a click, and must not: a focused table eats
/// the digit cue hotkeys (#750). So the key works for the whole window.
final class CueDeleteUITests: OnlyCueUITestCase {

    /// One launch for all three, because each ends by undoing back to the start.
    func test_deleteAfterEveryMouseSelection_isOneUndoStep() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        XCTContext.runActivity(named: "a click on a row's stripe") { _ in
            stripe(0, in: app).click()
            assertDelete(removes: Array(before.prefix(1)), from: before, in: app)
        }
        XCTContext.runActivity(named: "a ⇧-click range") { _ in
            stripe(0, in: app).click()
            XCUIElement.perform(withKeyModifiers: .shift) { stripe(2, in: app).click() }
            assertDelete(removes: Array(before.prefix(3)), from: before, in: app)
        }
        XCTContext.runActivity(named: "a click on a timeline marker") { _ in
            let markerID = before[1].replacingOccurrences(of: "cueRow-", with: "cueMarker-")
            app.descendants(matching: .any).matching(identifier: markerID).firstMatch.click()
            assertDelete(removes: [before[1]], from: before, in: app)
        }
        XCTContext.runActivity(named: "the forward-delete key") { _ in
            stripe(0, in: app).click()
            assertDelete(removes: [before[0]], from: before, key: .forwardDelete, in: app)
        }
    }

    /// The Mini Player can be key while the document stays main, and shortcuts
    /// the key window does not claim go on to the main one.
    func test_deleteInTheMiniPlayer_leavesTheSelectedCues() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        app.typeKey("m", modifierFlags: [.command, .option])
        let panel = app.windows.containing(.any, identifier: "miniPlayerBar").firstMatch
        XCTAssertTrue(panel.appears(within: 5), "⌘⌥M must open the Mini Player")
        // Its title bar: the body would scrub or press a button.
        panel.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0)).withOffset(CGVector(dx: 0, dy: 8)).click()
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.forwardDelete, modifierFlags: [])

        XCTAssertTrue(holds(for: 1) { rowIDs(in: app) == before }, "the selected cues must stay")
    }

    /// A click that begins an edit also selects the row, so this is the case
    /// where a window-wide Delete could do real damage.
    func test_deleteWhileEditingAName_removesACharacter_notTheCue() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        app.staticTexts["Lights Up"].click()
        XCTAssertTrue(app.focusedField.appears(within: 3))
        app.typeKey(.rightArrow, modifierFlags: .command)
        app.typeKey(.delete, modifierFlags: [])
        app.typeText("\r")

        XCTAssertTrue(app.staticTexts["Lights U"].appears(within: 5), "one character must go")
        XCTAssertTrue(holds(for: 1) { rowIDs(in: app) == before }, "the cue must stay")
    }

    /// The cues stay selected behind the sheet, so its fields are the other
    /// place where Delete must mean "one character".
    func test_deleteInTheRenumberSheet_leavesTheSelectedCues() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        XCUIElement.perform(withKeyModifiers: .shift) { stripe(1, in: app).click() }
        try openRowMenu(in: app)
        app.menuItems["cueRowContextRenumberSelected"].click()
        let sheet = app.descendants(matching: .any).matching(identifier: "renumberCuesSheet").firstMatch
        XCTAssertTrue(sheet.appears(within: 5), "the renumber sheet must open")
        XCTAssertTrue(app.focusedField.appears(within: 5), "its first field must take the keyboard")
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.escape, modifierFlags: [])
        XCTAssertTrue(sheet.disappears(within: 5))

        XCTAssertTrue(holds(for: 1) { rowIDs(in: app) == before }, "the selected cues must stay")
    }

    /// The selection outlives a mode change, so the key has to check the mode.
    func test_deleteInShowAndLyricModes_removesNothing() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        for mode in ["Show Mode", "Lyric Mode"] {
            stripe(0, in: app).click()
            selectMode(mode, in: app)
            app.typeKey(.delete, modifierFlags: [])
            app.typeKey(.forwardDelete, modifierFlags: [])
            selectMode("Cue Mode", in: app)
            XCTAssertTrue(stripe(0, in: app).appears(within: 5))
            XCTAssertTrue(holds(for: 1) { rowIDs(in: app) == before }, "Delete must do nothing in \(mode)")
        }
    }

    func test_contextMenuDelete_removesTheWholeSelection() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        XCUIElement.perform(withKeyModifiers: .shift) { stripe(1, in: app).click() }
        try openRowMenu(in: app)
        let delete = app.menuItems["cueRowContextDelete"]
        XCTAssertTrue(delete.appears(within: 3), "the row menu must offer Delete")
        delete.click()
        waitForRows(Array(before.dropFirst(2)), in: app)

        app.typeKey("z", modifierFlags: .command)
        waitForRows(before, in: app)
    }

    // MARK: - Helpers

    private func selectMode(_ title: String, in app: XCUIApplication) {
        app.menuBars.menuBarItems["View"].click()
        app.menuItems[title].click()
    }

    /// Six cues, the first being "Lights Up". Its window is not titled `seed-`,
    /// so wait on the rows.
    private func launchSetList() throws -> XCUIApplication {
        let app = launchApp(seed: .setListActI)
        XCTAssertTrue(stripe(5, in: app).appears(within: 15), "the seed must show six cue rows")
        return app
    }

    private func openRowMenu(in app: XCUIApplication) throws {
        try openContextMenu(
            on: stripe(0, in: app),
            probe: app.menuItems["cueRowContextEditNotes"],
            describedAs: "cue row context menu"
        )
    }

    private func stripes(in app: XCUIApplication) -> XCUIElementQuery {
        app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'cueRow-'"))
    }

    private func stripe(_ index: Int, in app: XCUIApplication) -> XCUIElement {
        stripes(in: app).element(boundBy: index)
    }

    /// One stripe per row, so these are the rows in display order.
    private func rowIDs(in app: XCUIApplication) -> [String] {
        stripes(in: app).allElementsBoundByIndex.map(\.identifier)
    }

    private func assertDelete(
        removes gone: [String],
        from before: [String],
        key: XCUIKeyboardKey = .delete,
        in app: XCUIApplication,
        line: UInt = #line
    ) {
        app.typeKey(key, modifierFlags: [])
        waitForRows(before.filter { !gone.contains($0) }, in: app, line: line)
        app.typeKey("z", modifierFlags: .command)
        waitForRows(before, in: app, line: line)
    }

    private func waitForRows(_ expected: [String], in app: XCUIApplication, line: UInt = #line) {
        var rows: [String] = []
        _ = waitUntil(within: 5) {
            rows = rowIDs(in: app)
            return rows == expected
        }
        XCTAssertEqual(rows, expected, line: line)
    }
}
