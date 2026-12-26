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
        _ = try waitForSeedWindow(in: app)
        XCTAssertTrue(SettingsWindowFinder.open(in: app, above: app.windows.count))
        let tab = app.radioButtons["grandMA2"].exists ? app.radioButtons["grandMA2"] : app.buttons["grandMA2"]
        tab.click()

        let toggle = app.descendants(matching: .any)["mscEnableToggle"].firstMatch
        XCTAssertTrue(toggle.waitForExistence(timeout: 5))
        XCTAssertEqual("\(toggle.value ?? "")", "0")
        XCTAssertEqual(app.textFields["mscPortField"].value as? String, "6004")
        XCTAssertTrue(app.staticTexts["Not listening"].exists)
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
        XCTAssertTrue(window.waitForExistence(timeout: 5))
        XCTAssertTrue(window.staticTexts["Receiving is off — enable it in Settings → grandMA2."].exists)
        XCTAssertFalse(window.buttons["mscMonitorClear"].isEnabled)
    }
}
