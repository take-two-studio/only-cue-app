import XCTest

/// #912 — Show mode is read-only, and that includes the media list.
final class ShowModeMediaListUITests: OnlyCueUITestCase {

    /// Given a set list of three songs
    /// When the user switches to Show mode
    /// Then an open Edit Media closes without saving
    /// And no command that changes the media list is available
    func test_showMode_locksTheMediaList() throws {
        let app = launchApp(seed: .mediaColorTags)
        let window = try waitForSeedWindow(in: app)
        let row = window.descendants(matching: .any).matching(identifier: "itemRow").element(boundBy: 1)
        XCTAssertTrue(row.waitForExistence(timeout: 15), "the seed should list its songs")
        let pencils = window.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'inlineEditMedia-'"))
        let editing = ["Edit Media…", "Color", "Play Original Source Audio (with timecode)", "Remove"]

        XCTContext.runActivity(named: "Cue mode can edit") { _ in
            // The pencil only appears under the pointer.
            row.hover()
            XCTAssertTrue(pencils.firstMatch.waitForExistence(timeout: 3), "the song should have its pencil")
            checkSongMenu(of: row, in: app, enabled: editing)
            checkImportMenuItem(in: app, isEnabled: true)
        }

        XCTContext.runActivity(named: "Entering Show mode closes Edit Media") { _ in
            row.rightClick()
            app.menuItems["contextMenuEditMedia"].click()
            let name = app.textFields["mediaEditNameField"]
            XCTAssertTrue(name.waitForExistence(timeout: 5), "Edit Media should open")
            name.click()
            name.typeText("Unsaved draft")

            app.typeKey("3", modifierFlags: .command)

            XCTAssertTrue(name.waitForNonExistence(timeout: 5), "Edit Media should close")
            XCTAssertTrue(window.buttons["transportGo"].waitForExistence(timeout: 5), "the window should be in Show mode")
            XCTAssertTrue(row.staticTexts["Interlude.wav"].exists, "the draft should not be saved")
        }

        XCTContext.runActivity(named: "Show mode cannot edit") { _ in
            row.hover()
            XCTAssertFalse(pencils.firstMatch.waitForExistence(timeout: 1), "the song should not have a pencil")
            checkSongMenu(
                of: row,
                in: app,
                enabled: ["Show in Finder", "Send to grandMA2…", "Export grandMA2 plugin…"],
                disabled: editing
            )
            checkImportMenuItem(in: app, isEnabled: false)
        }
    }

    /// Given a song playing in Show mode
    /// When the user clicks another song
    /// Then the first one keeps playing
    /// And clicking the same song again while paused switches to it
    func test_showMode_clickingAnotherSong_waitsUntilPaused() throws {
        let app = launchApp(seed: .mediaColorTags)
        let window = try waitForSeedWindow(in: app)
        let clock = window.descendants(matching: .any)["module-clock"].firstMatch
        XCTAssertTrue(clock.staticTexts["Opening.wav"].waitForExistence(timeout: 15), "the first song should be active")
        app.typeKey("3", modifierFlags: .command)
        XCTAssertTrue(window.buttons["transportGo"].waitForExistence(timeout: 5), "the window should be in Show mode")

        let play = window.buttons["transportPlayPause"]
        let other = window.descendants(matching: .any).matching(identifier: "itemRow").element(boundBy: 1)
        play.click()
        other.click()

        XCTAssertFalse(
            clock.staticTexts["Interlude.wav"].waitForExistence(timeout: 2),
            "a click should not replace the song that is playing"
        )
        XCTAssertTrue(clock.staticTexts["Opening.wav"].exists)
        let readout = window.staticTexts["currentTimeReadout"]
        let before = readout.value as? String
        expectation(for: NSPredicate(format: "value != %@", before ?? ""), evaluatedWith: readout)
        waitForExpectations(timeout: 3)

        // The same row as before: the list must not think it is already selected.
        play.click()
        other.click()
        XCTAssertTrue(
            clock.staticTexts["Interlude.wav"].waitForExistence(timeout: 5),
            "while paused, a click should switch songs"
        )
    }

    /// Fails, rather than skips, when the menu does not open: a skip would hide a
    /// regression.
    private func checkSongMenu(
        of row: XCUIElement,
        in app: XCUIApplication,
        enabled: [String],
        disabled: [String] = []
    ) {
        row.rightClick()
        XCTAssertTrue(app.menuItems["contextMenuEditMedia"].waitForExistence(timeout: 3), "the song's menu should open")
        for title in enabled {
            XCTAssertTrue(app.menuItems[title].firstMatch.isEnabled, "'\(title)' should be available")
        }
        for title in disabled {
            XCTAssertFalse(app.menuItems[title].firstMatch.isEnabled, "'\(title)' should not be available")
        }
        app.typeKey(.escape, modifierFlags: [])
    }

    private func checkImportMenuItem(in app: XCUIApplication, isEnabled: Bool) {
        app.menuBars.menuBarItems["File"].click()
        let item = app.menuBars.menuItems["Import Media…"]
        XCTAssertTrue(item.waitForExistence(timeout: 3))
        XCTAssertEqual(item.isEnabled, isEnabled, "Import Media in the File menu")
        app.typeKey(.escape, modifierFlags: [])
    }
}
