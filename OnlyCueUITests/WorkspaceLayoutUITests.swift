import XCTest

/// Arranging the document window's modules.
final class WorkspaceLayoutUITests: OnlyCueUITestCase {

    fileprivate func element(_ app: XCUIApplication, _ identifier: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: identifier).firstMatch
    }

    /// Scenario: Hiding the cue list
    ///   Given the cue list is visible
    ///   When the designer presses ⌥⌘I
    ///   Then the cue list is gone
    ///   And pressing ⌥⌘I again puts it back where it was
    func test_optionCommandI_togglesTheCueList() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)

        let cues = element(app, "module-cues")
        XCTAssertTrue(cues.appears(within: 15), "the cue list should be visible on a seeded document")
        let frame = cues.settledFrame()

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(
            cues.disappears(within: 5),
            "⌥⌘I should hide the cue list"
        )
        XCTAssertTrue(viewMenuHasItem("Show Cue List", in: app), "the menu title follows the window (#719)")
        XCTAssertTrue(viewMenuHasItem("Hide Media", in: app))

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(cues.appears(within: 5), "⌥⌘I should bring the cue list back")
        XCTAssertTrue(waitUntil(within: 5) { cues.frame == frame }, "\(cues.frame) should be \(frame) again")
    }

    private func viewMenuHasItem(_ title: String, in app: XCUIApplication) -> Bool {
        app.menuBars.menuBarItems["View"].click()
        defer { app.typeKey(.escape, modifierFlags: []) }
        return app.menuBars.menuItems[title].appears(within: 5)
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
        XCTAssertTrue(markers.firstMatch.appears(within: 15))
        XCTAssertTrue(waitUntil(within: 5) { markers.count == 3 }, "3 markers expected, got \(markers.count)")

        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(element(app, "cueListPane").disappears(within: 5))
        markers.element(boundBy: 1).click()
        app.menuBars.menuBarItems["Cue"].click()
        app.menuItems["Duplicate at Playhead"].click()

        XCTAssertTrue(waitUntil(within: 5) { markers.count == 4 }, "4 markers expected, got \(markers.count)")
    }

    /// Scenario: Resizing the waveform
    ///   Given a video is loaded
    ///   When the designer drags the gap between the video and the waveform
    ///   Then the waveform height follows the drag and the video takes the rest
    func test_draggingTheGapAboveTheWaveform_resizesBothSides() throws {
        let app = launchApp(seed: .videoProject)
        let waveform = element(app, "module-waveform")
        let video = element(app, "module-video")
        XCTAssertTrue(waveform.appears(within: 15))
        XCTAssertTrue(video.exists)
        let before = (waveform: waveform.settledFrame().height, video: video.settledFrame().height)

        let gap = element(app, "moduleDivider-1-0")
        XCTAssertFalse(gap.label.isEmpty, "VoiceOver needs a name for the gap")
        let grip = gap.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        grip.click(forDuration: 0.1, thenDragTo: grip.withOffset(CGVector(dx: 0, dy: -80)))

        _ = waitUntil(within: 5) { abs(waveform.frame.height - before.waveform - 80) <= 4 }
        XCTAssertEqual(waveform.settledFrame().height, before.waveform + 80, accuracy: 4)
        XCTAssertEqual(video.settledFrame().height, before.video - 80, accuracy: 4)
    }

    /// Scenario: Showing a module in a window too small for it
    ///   Given Media is hidden and the window is made as narrow as it goes
    ///   When the designer shows Media again
    ///   Then the window grows enough for every module to fit
    func test_showingAModule_growsAWindowThatIsTooSmall() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let media = element(app, "module-media")
        XCTAssertTrue(media.appears(within: 15))
        app.typeKey("s", modifierFlags: [.command, .control])
        XCTAssertTrue(media.disappears(within: 5))

        let window = app.windows.firstMatch
        let edge = window.coordinate(withNormalizedOffset: CGVector(dx: 1, dy: 0.5))
        edge.click(forDuration: 0.1, thenDragTo: edge.withOffset(CGVector(dx: -600, dy: 0)))
        _ = waitUntil(within: 5) { window.frame.width < 1000 }
        let narrow = window.settledFrame().width
        XCTAssertLessThan(narrow, 1000)
        XCTAssertGreaterThan(narrow, 800, "the window can't get smaller than its modules need")

        app.typeKey("s", modifierFlags: [.command, .control])
        XCTAssertTrue(media.appears(within: 5))
        XCTAssertTrue(
            waitUntil(within: 5) { window.frame.width > narrow + 150 },
            "the window should grow from \(narrow), was \(window.frame.width)"
        )
        let cues = element(app, "module-cues")
        XCTAssertLessThanOrEqual(cues.settledFrame().maxX, window.settledFrame().maxX + 1)
    }

    /// Scenario: The mode switcher does not depend on any module
    ///   Given the media and cue list are hidden
    ///   Then the mode can still be switched, and each mode keeps its own modules
    func test_modeSwitcher_worksWithModulesHidden() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let media = element(app, "module-media")
        XCTAssertTrue(media.appears(within: 15))

        app.typeKey("s", modifierFlags: [.command, .control])
        XCTAssertTrue(media.disappears(within: 5), "⌃⌘S should hide the media module")
        app.typeKey("i", modifierFlags: [.command, .option])
        XCTAssertTrue(element(app, "module-cues").disappears(within: 5))

        app.buttons["editorModeSegment-lyric"].click()
        XCTAssertTrue(element(app, "module-lyrics").appears(within: 5))
        XCTAssertTrue(media.appears(within: 5), "hiding media in Cue mode leaves Lyric mode alone")
    }
}

extension WorkspaceLayoutUITests {

    /// Scenario: Stacking two modules
    ///   When the designer drags Media onto the middle of the cue list
    ///   Then both share one area as tabs
    ///   And clicking a tab brings that module to the front
    func test_draggingAHeaderOntoAnotherModule_makesTabs() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let media = element(app, "module-media")
        let cues = element(app, "module-cues")
        XCTAssertTrue(media.appears(within: 15))
        let waveform = element(app, "module-waveform")
        let widthBefore = waveform.settledFrame().width

        middle(of: element(app, "moduleHeader-media")).click(forDuration: 0.1, thenDragTo: middle(of: cues))

        XCTAssertTrue(cues.disappears(within: 5), "Media should now cover the cue list")
        XCTAssertTrue(media.exists)
        _ = waitUntil(within: 5) { waveform.frame.width > widthBefore }
        XCTAssertGreaterThan(waveform.settledFrame().width, widthBefore, "the waveform takes the space Media left")

        element(app, "moduleHeader-cues").click()
        XCTAssertTrue(cues.appears(within: 5))
        XCTAssertTrue(media.disappears(within: 5))
    }

    /// Scenario: Hiding and showing a module from the menu
    func test_modulesMenu_hidesAndShowsAModule() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let clock = element(app, "module-clock")
        XCTAssertTrue(clock.appears(within: 15))

        chooseModule("Clock", in: app)
        XCTAssertTrue(clock.disappears(within: 5))
        chooseModule("Clock", in: app)
        XCTAssertTrue(clock.appears(within: 5))
    }

    private func middle(of element: XCUIElement) -> XCUICoordinate {
        element.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
    }

    private func chooseModule(_ title: String, in app: XCUIApplication) {
        app.menuBars.menuBarItems["View"].click()
        app.menuBars.menuItems["Workspace"].hover()
        let modules = app.menuBars.menuItems["Modules"]
        XCTAssertTrue(modules.appears(within: 5))
        modules.hover()
        let item = app.menuBars.menuItems[title]
        XCTAssertTrue(item.appears(within: 5))
        item.click()
    }

    /// Scenario: Choosing a built-in workspace and going back
    ///   Given a rearranged Default workspace
    ///   When the designer chooses Full-Width Waveform
    ///   Then the waveform spans the window
    ///   And choosing Default shows the rearranged version
    ///   And Reset to Saved Layout brings back the original
    func test_workspaceMenu_switchesAndResets() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let media = element(app, "module-media")
        XCTAssertTrue(media.appears(within: 15))
        app.typeKey("s", modifierFlags: [.command, .control])
        XCTAssertTrue(media.disappears(within: 5))

        chooseWorkspaceItem("Full-Width Waveform", in: app)
        XCTAssertTrue(media.appears(within: 5))
        let waveform = element(app, "module-waveform")
        let window = app.windows.firstMatch
        XCTAssertTrue(
            waitUntil(within: 5) { abs(waveform.frame.width - window.frame.width) <= 2 },
            "the waveform should span the window: \(waveform.frame.width) of \(window.frame.width)"
        )

        chooseWorkspaceItem("Default", in: app)
        XCTAssertTrue(media.disappears(within: 5), "the change made to Default is remembered")

        chooseWorkspaceItem("Reset to Saved Layout", in: app)
        XCTAssertTrue(media.appears(within: 5))
    }

    /// Scenario: Saving changes
    ///   Given the workspace "Focus" is rearranged
    ///   When the designer chooses Save Changes to Workspace
    ///   Then there is nothing left to save or reset
    func test_saveChanges_makesThemTheSavedVersion() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let media = element(app, "module-media")
        XCTAssertTrue(media.appears(within: 15))
        chooseWorkspaceItem("Save Current Layout As…", in: app)
        let field = element(app, "workspaceNameField")
        XCTAssertTrue(field.appears(within: 5))
        field.click()
        field.typeText("Focus")
        element(app, "workspaceNameCommitButton").click()
        XCTAssertTrue(field.disappears(within: 5))

        app.typeKey("s", modifierFlags: [.command, .control])
        XCTAssertTrue(media.disappears(within: 5))
        chooseWorkspaceItem("Save Changes to Workspace", in: app)

        app.menuBars.menuBarItems["View"].click()
        app.menuBars.menuItems["Workspace"].hover()
        let reset = app.menuBars.menuItems["Reset to Saved Layout"]
        XCTAssertTrue(reset.appears(within: 5))
        XCTAssertFalse(reset.isEnabled)
        XCTAssertFalse(app.menuBars.menuItems["Save Changes to Workspace"].isEnabled)
        app.typeKey(.escape, modifierFlags: [])
    }

    private func chooseWorkspaceItem(_ title: String, in app: XCUIApplication) {
        app.menuBars.menuBarItems["View"].click()
        app.menuBars.menuItems["Workspace"].hover()
        let item = app.menuBars.menuItems[title]
        XCTAssertTrue(item.appears(within: 5))
        item.click()
    }
}
