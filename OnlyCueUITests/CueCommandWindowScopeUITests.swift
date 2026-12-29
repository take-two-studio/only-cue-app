import XCTest

/// #881: a Cue menu command edits the document in front and no other, even when
/// the other one has a selected cue.
///
/// Uses Duplicate at Playhead, because the number of rows shows whether it ran.
final class CueCommandWindowScopeUITests: OnlyCueUITestCase {

    func test_cueCommand_leavesTheDocumentBehindAlone() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let seeded = try waitForSeedWindow(in: app)
        let title = seeded.title
        try selectFirstCue(in: seeded)

        openEmptyDocument(in: app)
        duplicateAtPlayhead(in: app)
        XCTAssertTrue(
            holds(for: 1) { rows(in: app.windows[title]).count == 3 },
            "The document behind must not change."
        )

        // The same command does work once that document is in front, so the
        // selection was there all along.
        bringSeededDocumentForward(in: app)
        duplicateAtPlayhead(in: app)
        XCTAssertTrue(waitForRowCount(4, in: app.windows[title]))
    }

    func test_cueCommand_leavesAMinimizedDocumentAlone() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let seeded = try waitForSeedWindow(in: app)
        let title = seeded.title
        try selectFirstCue(in: seeded)

        openEmptyDocument(in: app)
        bringSeededDocumentForward(in: app)
        app.typeKey("m", modifierFlags: .command)
        Thread.sleep(forTimeInterval: 1.5)
        duplicateAtPlayhead(in: app)

        bringSeededDocumentForward(in: app)
        XCTAssertTrue(waitForRowCount(3, in: app.windows[title]), "The document should come back.")
        XCTAssertTrue(
            holds(for: 1) { rows(in: app.windows[title]).count == 3 },
            "The minimized document must not change."
        )
    }

    // MARK: - Helpers

    private func rows(in window: XCUIElement) -> XCUIElementQuery {
        window.descendants(matching: .any)
            .matching(NSPredicate(format: "identifier BEGINSWITH 'cueRow-'"))
    }

    private func selectFirstCue(in window: XCUIElement) throws {
        let row = rows(in: window).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 15), "The seeded document should list its cues.")
        XCTAssertEqual(rows(in: window).count, 3)
        row.click()
        Thread.sleep(forTimeInterval: 0.5)
    }

    private func openEmptyDocument(in app: XCUIApplication) {
        let before = app.windows.count
        app.typeKey("n", modifierFlags: .command)
        let opened = NSPredicate { _, _ in app.windows.count > before }
        let result = XCTWaiter().wait(for: [expectation(for: opened, evaluatedWith: nil)], timeout: 10)
        XCTAssertEqual(result, .completed, "Command-N should open a second document.")
        Thread.sleep(forTimeInterval: 0.5)
    }

    private func bringSeededDocumentForward(in app: XCUIApplication) {
        let windowMenu = app.menuBars.menuBarItems["Window"]
        windowMenu.click()
        windowMenu.menuItems
            .matching(NSPredicate(format: "title BEGINSWITH 'seed-'"))
            .firstMatch
            .click()
        Thread.sleep(forTimeInterval: 1)
    }

    private func duplicateAtPlayhead(in app: XCUIApplication) {
        app.menuBars.menuBarItems["Cue"].click()
        app.menuBars.menuItems["Duplicate at Playhead"].click()
        Thread.sleep(forTimeInterval: 0.5)
    }

    private func waitForRowCount(_ count: Int, in window: XCUIElement) -> Bool {
        let settled = NSPredicate { [self] _, _ in rows(in: window).count == count }
        return XCTWaiter().wait(for: [expectation(for: settled, evaluatedWith: nil)], timeout: 5) == .completed
    }
}
