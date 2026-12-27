import XCTest

/// #852 — Delete removes the selected cues however they were selected. The cue
/// list never takes the keyboard on a click, and must not: a focused table eats
/// the digit cue hotkeys (#750). So the key works for the whole window.
final class CueDeleteUITests: OnlyCueUITestCase {

    func test_stripeClick_thenDelete_removesTheCue_andUndoRestoresIt() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        app.typeKey(.delete, modifierFlags: [])
        waitForRows(Array(before.dropFirst()), in: app)

        app.typeKey("z", modifierFlags: .command)
        waitForRows(before, in: app)
    }

    func test_shiftClickRange_thenDelete_removesTheRange_inOneUndoStep() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        XCUIElement.perform(withKeyModifiers: .shift) { stripe(2, in: app).click() }
        app.typeKey(.delete, modifierFlags: [])
        waitForRows(Array(before.dropFirst(3)), in: app)

        app.typeKey("z", modifierFlags: .command)
        waitForRows(before, in: app)
    }

    func test_timelineMarkerClick_thenDelete_removesThatCue() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)
        let target = try XCTUnwrap(before.dropFirst().first)

        let marker = app.descendants(matching: .any)
            .matching(identifier: target.replacingOccurrences(of: "cueRow-", with: "cueMarker-")).firstMatch
        XCTAssertTrue(marker.waitForExistence(timeout: 10), "the cue must have a marker on the timeline")
        marker.click()
        app.typeKey(.delete, modifierFlags: [])

        waitForRows(before.filter { $0 != target }, in: app)
    }

    /// A click that begins an edit also selects the row, so this is the case
    /// where a window-wide Delete could do real damage.
    func test_deleteWhileEditingAName_removesACharacter_notTheCue() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        app.staticTexts["Lights Up"].click()
        XCTAssertTrue(app.textFields.firstMatch.waitForExistence(timeout: 3))
        app.typeKey(.rightArrow, modifierFlags: .command)
        app.typeKey(.delete, modifierFlags: [])
        app.typeText("\r")

        XCTAssertTrue(app.staticTexts["Lights U"].waitForExistence(timeout: 5), "one character must go")
        XCTAssertEqual(rowIDs(in: app), before)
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
        XCTAssertTrue(sheet.waitForExistence(timeout: 5), "the renumber sheet must open")
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.escape, modifierFlags: [])
        XCTAssertTrue(sheet.waitForNonExistence(timeout: 5))

        XCTAssertEqual(rowIDs(in: app), before)
    }

    /// The selection outlives a mode change, so the key has to check the mode.
    func test_deleteInShowAndLyricModes_removesNothing() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        for mode in ["Show Mode", "Lyric Mode"] {
            stripe(0, in: app).click()
            selectMode(mode, in: app)
            app.typeKey(.delete, modifierFlags: [])
            selectMode("Cue Mode", in: app)
            XCTAssertTrue(stripe(0, in: app).waitForExistence(timeout: 5))
            XCTAssertEqual(rowIDs(in: app), before, "Delete must do nothing in \(mode)")
        }
    }

    func test_contextMenuDelete_removesTheWholeSelection() throws {
        let app = try launchSetList()
        let before = rowIDs(in: app)

        stripe(0, in: app).click()
        XCUIElement.perform(withKeyModifiers: .shift) { stripe(1, in: app).click() }
        try openRowMenu(in: app)
        let delete = app.menuItems["cueRowContextDelete"]
        XCTAssertTrue(delete.waitForExistence(timeout: 3), "the row menu must offer Delete")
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
        XCTAssertTrue(stripe(5, in: app).waitForExistence(timeout: 15), "the seed must show six cue rows")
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

    private func waitForRows(_ expected: [String], in app: XCUIApplication, line: UInt = #line) {
        let deadline = Date().addingTimeInterval(5)
        while rowIDs(in: app) != expected, Date() < deadline { Thread.sleep(forTimeInterval: 0.2) }
        XCTAssertEqual(rowIDs(in: app), expected, line: line)
    }
}
