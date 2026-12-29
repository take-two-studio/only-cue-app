import XCTest

/// Visual baseline for the tempo-grid overlay toggle (epic #199 leaf 5).
///
/// Like every XCUITest in this repo, this does not pass in a headless CI run
/// (the app never finishes launching there) — it's committed so a developer can
/// run it from Xcode against a real session. To see the grid itself you also
/// need a media item with a tempo map (Tools → Tempo Map…, leaf #205); this test
/// just exercises the View → Show Tempo Grid toggle and captures a screenshot.
final class TempoGridOverlayScreenshotTests: XCTestCase {

    override func setUpWithError() throws {
        continueAfterFailure = false
    }

    func test_showTempoGrid_toggle_visualBaseline() throws {
        let app = XCUIApplication()
        // Clean preferences, and no welcome sheet over the document.
        app.launchArguments += ["-ApplePersistenceIgnoreState", "YES", "--ui-test-reset", "--ui-test-first-launch=suppress"]
        app.launch()
        app.typeKey("n", modifierFlags: .command)            // new document

        XCTAssertTrue(
            app.buttons["importMediaButton"].appears(within: 10),
            "a document window should open"
        )

        XCTAssertTrue(app.focusedWindow.appears(within: 5), "the window should take the keyboard")

        // View → Show Tempo Grid (⇧⌘G in the default keymap).
        app.typeKey("g", modifierFlags: [.command, .shift])

        Foregrounding.activateRobustly(app)
        let screenshot = app.windows.firstMatch.appears(within: 2)
            ? app.windows.firstMatch.settledScreenshot()
            : XCUIScreen.main.screenshot()
        let attachment = XCTAttachment(screenshot: screenshot)
        attachment.name = "tempo-grid-toggle-baseline"
        attachment.lifetime = .keepAlways
        add(attachment)

        app.terminate()
    }
}
