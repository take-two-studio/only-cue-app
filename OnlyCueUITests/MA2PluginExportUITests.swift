import XCTest

final class MA2PluginExportUITests: OnlyCueUITestCase {

    /// #960
    ///
    /// Given a clip with unnumbered cues
    /// When the grandMA2 plugin is exported, and the folder picker is cancelled
    /// Then the sheet says how many cues will be numbered
    /// And the cues are still unnumbered
    func test_cancelledExport_leavesTheCuesUnnumbered() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        app.menuBars.menuBarItems["File"].click()
        app.menuItems["Export grandMA2 plugin…"].click()

        let note = app.staticTexts["3 cue(s) without a number will be numbered."].firstMatch
        XCTAssertTrue(note.appears(within: 5), "the sheet should say that cues get numbers")

        // By its title: the sheet's identifier hides those of its buttons.
        app.sheets.buttons["Export…"].click()
        let panel = app.descendants(matching: .any)["open-panel"].firstMatch
        XCTAssertTrue(panel.appears(within: 10), "missing numbers must not block the export")
        // The picker is in the tree before it is on screen, and misses a key until then.
        let cancel = panel.buttons["Cancel"].firstMatch
        XCTAssertTrue(waitUntil(within: 5) { cancel.exists && cancel.isHittable }, "the folder picker should be shown")
        app.typeKey(.escape, modifierFlags: [])
        XCTAssertTrue(panel.disappears(within: 5), "the folder picker should close")
        XCTAssertTrue(holds(for: 1) { note.exists }, "cancelling must not number the cues")
    }
}
