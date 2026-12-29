import XCTest

/// UI coverage for the per-media edit sheet (#279). Verifies the sheet's
/// composition (identity row + hero preview strip) opens from the sidebar row.
///
/// The right-click / inline-Save flows that used to live here were removed
/// (#548): they were excluded from CI (via `-skip-testing:` in `ci.yml`),
/// and the underlying command is unit-tested in
/// `CueCommandsUpdateMediaItemTests`. `openEditSheet` still skips gracefully if
/// the headless context-menu chord can't be synthesised.
final class MediaEditSheetUITests: OnlyCueUITestCase {

    /// Given a clip in the media list
    /// When the user opens Edit Media
    /// Then the sheet shows the clip's identity, its preview and its LTC state
    /// And the start timecode field holds a full timecode
    func test_editSheet_showsItsFields_andHoldsAFullTimecode() throws {
        let app = launchWithSeed(.threeCuesAt1And3And6)
        try openEditSheet(in: app)

        XCTContext.runActivity(named: "Identity and preview") { _ in
            let nameField = app.textFields["mediaEditNameField"]
            XCTAssertTrue(nameField.appears(within: 3), "Sheet should open.")
            XCTAssertTrue(
                app.descendants(matching: .any)
                    .matching(identifier: "mediaEditPreviewStrip").firstMatch.exists,
                "Hero preview strip should be present in the Edit Media sheet."
            )
            XCTAssertTrue(
                app.descendants(matching: .any)
                    .matching(identifier: "mediaEditIdentity").firstMatch.exists,
                "File-identity row should be present in the Edit Media sheet."
            )
        }

        // #793 — the designer confirms here whether a stripe was found, and
        // overrides the automatic channel.
        XCTContext.runActivity(named: "LTC channel and status") { _ in
            XCTAssertTrue(
                app.descendants(matching: .any)
                    .matching(identifier: "mediaEditLTCChannelPicker").firstMatch
                    .appears(within: 3),
                "LTC channel picker should be present in the Edit Media sheet (#793)."
            )
            let status = app.descendants(matching: .any)
                .matching(identifier: "mediaEditLTCStatus").firstMatch
            XCTAssertTrue(
                status.appears(within: 3),
                "LTC status line should be present in the Edit Media sheet (#793)."
            )
            let value = (status.value as? String) ?? status.label
            XCTAssertFalse(value.isEmpty, "LTC status line should carry a non-empty value, got empty string.")
        }

        XCTContext.runActivity(named: "Start timecode") { _ in
            let field = app.textFields["mediaEditStartTimecodeField"]
            XCTAssertTrue(field.appears(within: 3), "Start timecode field should exist.")
            field.click()
            field.typeKey("a", modifierFlags: .command)
            field.typeText("01:23:45:12")
            let value = (field.value as? String) ?? ""
            XCTAssertEqual(value, "01:23:45:12", "the field should hold a full timecode, got \(value)")

            // Regression (#649): the input box must be wide enough to show a full
            // timecode, not squeezed to a few characters by an external prompt label.
            // (Before the fix the box measured ~35pt; the fix moves the hint to an
            // in-field prompt so the frame width goes to the input box.)
            XCTAssertGreaterThan(
                field.frame.width,
                100,
                "the timecode input box should fill its width (was \(field.frame.width))"
            )
        }
    }

    /// #864
    ///
    /// Given a stereo clip whose right channel carries no readable timecode
    /// When the user names Right as the LTC channel
    /// Then the sheet says it is filtered without readable timecode
    /// And the active clip shows it muted, with no timecode, without a clip switch
    /// And undo removes the filter
    func test_namingAnUndecodableChannel_filtersItOnTheActiveClip() throws {
        let app = launchWithSeed(.splitChannels)
        try openEditSheet(in: app)

        let picker = app.popUpButtons["mediaEditLTCChannelPicker"]
        XCTAssertTrue(picker.appears(within: 5), "LTC channel picker should be present.")
        // The picker lists the channels only once the file has been read.
        let status = app.staticTexts["mediaEditLTCStatus"]
        XCTAssertTrue(waitUntil(within: 15) { status.exists && status.value as? String != "Detecting…" })
        picker.click()
        // Within the picker: the Window menu has a "Right" of its own.
        let right = picker.menuItems["Right"]
        XCTAssertTrue(right.appears(within: 5), "A stereo file should offer Left and Right.")
        right.click()

        XCTAssertTrue(
            status.shows("Right channel filtered · no readable timecode", within: 15),
            "Naming the right channel should filter it."
        )
        let cancel = app.buttons["mediaEditCancel"]
        cancel.click()
        XCTAssertTrue(cancel.disappears(within: 5), "The sheet should close.")

        let badge = app.staticTexts.matching(NSPredicate(format: "value == %@", "R = LTC (muted)")).firstMatch
        XCTAssertTrue(badge.appears(within: 5), "The filter should reach the active clip.")

        app.typeKey("z", modifierFlags: .command)
        XCTAssertTrue(badge.disappears(within: 5), "Undo should remove the filter.")
    }

    /// #868
    ///
    /// Given a clip whose audio cannot be read
    /// When the user continues without it and opens Edit Media
    /// Then the LTC status says so, not "Not found"
    func test_unreadableAudio_isNotReportedAsMissingLTC() throws {
        let app = launchWithSeed(.unreadableAudio)
        // Scoped to the alert: macOS can mirror its buttons on a Touch Bar.
        let proceed = app.sheets.buttons["Continue without media"]
        XCTAssertTrue(proceed.appears(within: 15), "The app should say the file could not be opened.")
        proceed.click()
        try openEditSheet(in: app)

        let status = app.staticTexts["mediaEditLTCStatus"]
        XCTAssertTrue(
            status.shows("Could not read the audio", within: 15),
            "The status should say the audio could not be read."
        )
    }

    /// Opens the per-media edit sheet by right-clicking the sidebar row and
    /// activating the "Edit Media…" menu item. Tolerant of CI right-click
    /// hit-test flakiness — falls back to coordinate-based right-click before
    /// `XCTSkip`ing.
    private func openEditSheet(in app: XCUIApplication) throws {
        let row = app.descendants(matching: .any).matching(identifier: "itemRow").firstMatch
        XCTAssertTrue(row.appears(within: 15), "Sidebar media row should appear after seed opens.")
        Thread.sleep(forTimeInterval: 1)
        row.click()
        Thread.sleep(forTimeInterval: 0.3)

        let editMenuItem = app.menuItems["contextMenuEditMedia"]

        row.rightClick()
        if editMenuItem.appears(within: 2) {
            editMenuItem.click()
            return
        }

        // Coordinate-based right-click fallback for the headless CI hit-test
        // path that doesn't see the element's center via `.rightClick()`.
        let coord = row.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        coord.rightClick()
        if editMenuItem.appears(within: 2) {
            editMenuItem.click()
            return
        }

        try XCTSkipIf(true, "CI: context menu did not appear via right-click. Unit-level coverage is authoritative.")
    }

    private func launchWithSeed(_ key: SeedKey) -> XCUIApplication {
        launchApp(seed: key)
    }
}
