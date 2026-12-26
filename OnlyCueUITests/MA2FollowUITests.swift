import XCTest

/// #898 — Follow MA2 in the running app, driven by real MSC datagrams. The seed
/// has "Song A" (active, Exec 108.1) and "Song B" (Exec 104.1), each with cue 1
/// at 5 s and cue 2 at 15 s.
final class MA2FollowUITests: OnlyCueUITestCase {

    private let console = ConsoleSender()

    /// Scenario: Follow is off
    /// Given a document was just opened
    /// When the console executes a cue
    /// Then nothing moves and the monitor lists the message
    func test_offByDefault_nothingMovesAndTheMonitorListsTheMessage() throws {
        let app = try launch()
        XCTAssertEqual(followButton(in: app).value as? String, "Off")
        console.go(cue: "1.000", exec: "1.104")

        app.menuBars.menuBarItems["Tools"].click()
        app.menuItems["MSC Monitor…"].click()
        let monitor = app.windows["MSC Monitor"]
        XCTAssertTrue(monitor.staticTexts["Follow MA2 is off"].waitForExistence(timeout: 5))
        XCTAssertTrue(monitor.staticTexts["Exec 104.1"].exists)
        XCTAssertEqual(songName(in: app), "Song A")
        XCTAssertEqual(clockSeconds(in: app), 0)
    }

    /// Scenario: Go on the console moves OnlyCue
    /// Given Follow MA2 is on and the song is on executor 108.1
    /// When the console executes cue 2 on executor 108.1
    /// Then OnlyCue seeks to cue 2 and plays
    ///
    /// Scenario: The console echoes a timecode cue
    /// Given OnlyCue is playing
    /// When the console reports the cue that playback just passed
    /// Then playback continues without a jump
    func test_goForTheActiveSong_playsAndItsEchoIsIgnored() throws {
        let app = try launch()
        turnOn(in: app)
        console.go(cue: "2.000", exec: "1.108")
        console.go(cue: "2.000", exec: "1.108")
        assertPlaying("Song A", from: 15, in: app)

        app.menuBars.menuBarItems["Tools"].click()
        app.menuItems["MSC Monitor…"].click()
        let monitor = app.windows["MSC Monitor"]
        XCTAssertTrue(monitor.staticTexts["Jumping to the Cue"].waitForExistence(timeout: 5))
        XCTAssertTrue(monitor.staticTexts["Ignored: close to the current timecode"].exists)
    }

    /// Scenario: Go for another song, in every mode
    /// Given song A is active and song B is on executor 104.1
    /// When the console executes a cue on executor 104.1
    /// Then OnlyCue switches to song B and plays from that cue
    func test_goForAnotherSong_switchesAndPlaysInCueMode() throws {
        let app = try launch()
        turnOn(in: app)
        console.go(cue: "1.000", exec: "1.104")
        assertPlaying("Song B", from: 5, in: app)
        try attachScreenshot(named: "follow-ma2-on", in: app)
    }

    func test_goForAnotherSong_switchesAndPlaysInShowMode() throws {
        let app = try launch()
        app.buttons["editorModeSegment-show"].click()
        turnOn(in: app)
        console.go(cue: "2.000", exec: "1.104")
        assertPlaying("Song B", from: 15, in: app)
    }

    /// Lyric mode hides the clock, so the result is read after going back.
    func test_goForAnotherSong_switchesAndPlaysInLyricMode() throws {
        let app = try launch()
        turnOn(in: app)
        app.buttons["editorModeSegment-lyric"].click()
        XCTAssertTrue(element(app, "module-lyrics").waitForExistence(timeout: 5))
        console.go(cue: "1.000", exec: "1.104")
        app.buttons["editorModeSegment-cue"].click()
        assertPlaying("Song B", from: 5, in: app)
    }

    /// Scenario: Turning it off again
    /// Given the button was turned on and off
    /// When the console executes a cue
    /// Then nothing moves
    func test_turningItOff_stopsFollowing() throws {
        let app = try launch()
        turnOn(in: app)
        followButton(in: app).click()
        XCTAssertTrue(wait(for: "Off", in: app))
        console.go(cue: "1.000", exec: "1.104")
        Thread.sleep(forTimeInterval: 1)
        XCTAssertEqual(songName(in: app), "Song A")
        XCTAssertEqual(clockSeconds(in: app), 0)
    }

    /// Scenario: Receiving is off
    /// When the user clicks the button
    /// Then Settings opens at the grandMA2 tab
    func test_whenReceivingIsOff_theButtonOpensSettings() throws {
        let app = launchApp(seed: .followMA2)
        _ = try waitForSeedWindow(in: app)
        let button = followButton(in: app)
        XCTAssertTrue(button.waitForExistence(timeout: 10))
        XCTAssertEqual(button.value as? String, "Unavailable")
        button.click()
        XCTAssertTrue(element(app, "mscEnableToggle").waitForExistence(timeout: 5))
    }

    // MARK: - Helpers

    private func launch() throws -> XCUIApplication {
        let app = launchApp(seed: .followMA2, extraArguments: [console.launchArgument])
        _ = try waitForSeedWindow(in: app)
        XCTAssertTrue(followButton(in: app).waitForExistence(timeout: 10))
        return app
    }

    private func turnOn(in app: XCUIApplication) {
        followButton(in: app).click()
        XCTAssertTrue(wait(for: "On", in: app), "the button should turn on")
    }

    private func wait(for value: String, in app: XCUIApplication) -> Bool {
        let matches = expectation(for: NSPredicate(format: "value == %@", value), evaluatedWith: followButton(in: app))
        return XCTWaiter().wait(for: [matches], timeout: 5) == .completed
    }

    private func assertPlaying(
        _ song: String,
        from time: Double,
        in app: XCUIApplication,
        file: StaticString = #filePath,
        line: UInt = #line
    ) {
        let isSong = expectation(
            for: NSPredicate(format: "value == %@ OR label == %@", song, song),
            evaluatedWith: element(app, "activeMediaNameHeader")
        )
        XCTAssertEqual(XCTWaiter().wait(for: [isSong], timeout: 10), .completed, "expected \(song)", file: file, line: line)
        let first = clockSeconds(in: app)
        XCTAssertGreaterThanOrEqual(first, time, "played from before the cue", file: file, line: line)
        // Reading the screen takes a second or two; the next cue is 10 s away.
        XCTAssertLessThan(first, time + 9, file: file, line: line)
        Thread.sleep(forTimeInterval: 0.5)
        XCTAssertGreaterThan(clockSeconds(in: app), first, "not playing", file: file, line: line)
    }

    private func followButton(in app: XCUIApplication) -> XCUIElement {
        app.buttons["ma2FollowButton"].firstMatch
    }

    private func element(_ app: XCUIApplication, _ identifier: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: identifier).firstMatch
    }

    private func songName(in app: XCUIApplication) -> String {
        text(of: element(app, "activeMediaNameHeader"))
    }

    /// The clock shows `HH:MM:SS:FF`; frames are counted at 30 per second.
    private func clockSeconds(in app: XCUIApplication) -> Double {
        let parts = text(of: element(app, "playheadClock")).split(whereSeparator: { ":;".contains($0) }).compactMap { Double($0) }
        guard parts.count == 4 else { return -1 }
        return parts[0] * 3600 + parts[1] * 60 + parts[2] + parts[3] / 30
    }

    private func text(of element: XCUIElement) -> String {
        if let value = element.value as? String, !value.isEmpty { return value }
        return element.label
    }

    private func attachScreenshot(named name: String, in app: XCUIApplication) throws {
        let attachment = XCTAttachment(screenshot: try waitForSeedWindow(in: app).screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
