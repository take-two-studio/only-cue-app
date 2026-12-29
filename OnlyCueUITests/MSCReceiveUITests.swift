import XCTest

/// #897 — the MSC receiver's settings and monitor. Receiving stays off here:
/// turning it on would raise the macOS firewall prompt over the tests.
final class MSCReceiveUITests: OnlyCueUITestCase {

    /// Scenario: Receiving is off until the user turns it on
    /// Given a fresh install
    /// When Settings → grandMA2 opens
    /// Then the switch is off, the port is 6004 and the receiver is not listening
    func test_settings_defaultToOffOnPort6004() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let toggle = try openSettings(in: app)
        XCTAssertEqual("\(toggle.value ?? "")", "0")
        XCTAssertEqual(app.textFields["mscPortField"].value as? String, "6004")
        XCTAssertTrue(app.staticTexts["Not listening"].exists)
    }

    /// Scenario: A typed port counts without pressing Return
    /// Given a port was typed over 6004
    /// When the user clicks the switch straight away
    /// Then the receiver uses the typed port
    ///
    /// The port is out of range, so no socket opens and no prompt appears.
    func test_typedPort_isUsedWhenTheSwitchIsClicked() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let toggle = try openSettings(in: app)
        let field = app.textFields["mscPortField"]
        field.click()
        app.typeKey("a", modifierFlags: .command)
        field.typeText("70000")
        toggle.click()
        XCTAssertTrue(app.staticTexts["The port must be between 1 and 65535"].appears(within: 5))
    }

    /// Scenario: The monitor opens in its own window
    /// When the user chooses Tools → MSC Monitor…
    /// Then a window opens and says that receiving is off
    func test_monitor_opensFromTheToolsMenu() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        app.menuBars.menuBarItems["Tools"].click()
        app.menuItems["MSC Monitor…"].click()

        let window = app.windows["MSC Monitor"]
        XCTAssertTrue(window.appears(within: 5))
        XCTAssertTrue(window.staticTexts["Receiving is off — enable it in Settings → grandMA2."].appears(within: 5))
        XCTAssertFalse(window.buttons["mscMonitorClear"].isEnabled)
    }

    /// Scenario: The monitor does not get in the way of document commands
    /// Given one document and the MSC monitor in front of it
    /// When the user presses ⌘⌥M
    /// Then the Mini Player opens for that document
    func test_documentCommands_workWhileTheMonitorIsInFront() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        app.menuBars.menuBarItems["Tools"].click()
        app.menuItems["MSC Monitor…"].click()
        XCTAssertTrue(
            waitUntil(within: 5) { app.focusedWindow.exists && app.focusedWindow.title == "MSC Monitor" },
            "the monitor should be in front"
        )

        app.typeKey("m", modifierFlags: [.command, .option])
        XCTAssertTrue(app.descendants(matching: .any)["miniPlayerBar"].appears(within: 5))
    }

    /// Opens Settings → grandMA2 and returns the receive switch.
    private func openSettings(in app: XCUIApplication) throws -> XCUIElement {
        _ = try waitForSeedWindow(in: app)
        XCTAssertTrue(SettingsWindowFinder.open(in: app, above: app.windows.count))
        let tab = app.radioButtons["grandMA2"].exists ? app.radioButtons["grandMA2"] : app.buttons["grandMA2"]
        tab.click()
        let toggle = app.descendants(matching: .any)["mscEnableToggle"].firstMatch
        XCTAssertTrue(toggle.appears(within: 5))
        return toggle
    }
}
