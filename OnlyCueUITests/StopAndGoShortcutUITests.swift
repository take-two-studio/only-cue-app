import XCTest

/// #919: Stop and GO use the keys set in Settings → Keyboard.
final class StopAndGoShortcutUITests: OnlyCueUITestCase {

    /// Given a clip is playing
    /// When Escape closes a sheet or cancels an inline edit
    /// Then playback goes on
    /// And when Escape is pressed with nothing else to close
    /// Then playback stops and the playhead returns to the start
    func test_escape_stopsPlayback_unlessItClosesSomethingElse() throws {
        let app = launchApp(seed: .setListActI)   // its cues have names
        waitForMedia(in: app)
        XCTAssertEqual(readout(app), Self.start)
        app.buttons["transportPlayPause"].click()
        XCTAssertTrue(waitUntil(within: 5) { readout(app) != Self.start }, "the clip should play")

        XCTContext.runActivity(named: "A sheet") { _ in
            app.menuBars.menuBarItems["Tools"].click()
            app.menuItems["Timecode Settings…"].click()
            XCTAssertTrue(app.sheets.firstMatch.appears(within: 5), "the sheet should open")
            app.typeKey(.escape, modifierFlags: [])
            XCTAssertTrue(app.sheets.firstMatch.disappears(within: 5), "Escape should close the sheet")
            XCTAssertTrue(isPlaying(app), "closing a sheet must not stop playback")
        }

        XCTContext.runActivity(named: "The playback rate") { _ in
            app.menuBars.menuBarItems["Playback"].click()
            app.menuItems["Speed Up"].click()
            let badge = app.buttons["playbackRateBadge"]
            XCTAssertTrue(badge.appears(within: 3), "the rate should show")
            badge.click()
            Thread.sleep(forTimeInterval: 0.5)
            app.typeKey(.escape, modifierFlags: [])
            XCTAssertTrue(isPlaying(app), "closing the rate control must not stop playback")
            Thread.sleep(forTimeInterval: 0.5)
        }

        XCTContext.runActivity(named: "An inline edit") { _ in
            app.staticTexts["Lights Up"].click()
            XCTAssertTrue(app.focusedField.appears(within: 3), "the name should be editable")
            app.typeKey(.escape, modifierFlags: [])
            XCTAssertTrue(app.focusedField.disappears(within: 3), "Escape should cancel the edit")
            XCTAssertTrue(isPlaying(app), "cancelling an edit must not stop playback")
        }

        app.typeKey(.escape, modifierFlags: [])
        XCTAssertTrue(waitUntil(within: 5) { readout(app) == Self.start }, "Escape should go back to the start")
        XCTAssertTrue(holds(for: 1) { readout(app) == Self.start }, "playback should have stopped")
    }

    /// Given GO is bound to G
    /// When G is pressed in Show mode
    /// Then the playhead moves to the next cue and plays
    /// And Return does nothing any more
    func test_go_usesItsKeyFromTheKeymap() throws {
        let keymap = Data(#"{"go":{"key":"g","modifiers":[]}}"#.utf8).map { String(format: "%02x", $0) }.joined()
        // "YES" goes with the seed: AppKit reads dashed arguments in pairs.
        let app = launchApp(seed: .threeCuesAt2And12And24, extraArguments: ["YES", "-keymap.v1", "<\(keymap)>"])
        _ = try waitForSeedWindow(in: app)
        waitForMedia(in: app)

        app.typeKey("g", modifierFlags: [])
        XCTAssertTrue(holds(for: 1) { readout(app) == Self.start }, "GO works only in Show mode")

        app.typeKey("3", modifierFlags: .command)
        XCTAssertTrue(app.buttons["transportGo"].appears(within: 5), "the window should be in Show mode")
        app.typeKey(.return, modifierFlags: [])
        XCTAssertTrue(holds(for: 1) { readout(app) == Self.start }, "Return is no longer GO")

        app.typeKey("g", modifierFlags: [])
        XCTAssertTrue(waitUntil(within: 5) { readout(app) >= "00:00:02:00" }, "G should go to the first cue")
        XCTAssertTrue(isPlaying(app), "GO should play")
    }

    private static let start = "00:00:00:00"

    private func readout(_ app: XCUIApplication) -> String {
        app.staticTexts["currentTimeReadout"].value as? String ?? ""
    }

    private func isPlaying(_ app: XCUIApplication) -> Bool {
        let before = readout(app)
        return waitUntil(within: 3) { readout(app) > before }
    }
}
