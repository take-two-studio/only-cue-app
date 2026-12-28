import XCTest

final class SettingsPanesUITests: OnlyCueUITestCase {

    /// One control from each pane. Audio has its own test, `AudioSettingsUITests`.
    private let panes = [
        (tab: "General", control: "languagePicker"),
        (tab: "Keyboard", control: "keymapChord.importMedia"),
        (tab: "OSC", control: "oscEnableToggle"),
        (tab: "MIDI", control: "midiDevicePicker"),
        (tab: "grandMA2", control: "ma2HostField")
    ]

    /// Given the Settings window
    /// When the user clicks each tab
    /// Then that tab's controls appear
    func test_everyTab_showsItsPane() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        XCTAssertTrue(SettingsWindowFinder.open(in: app, above: app.windows.count), "⌘, should open Settings")

        for pane in panes {
            XCTContext.runActivity(named: pane.tab) { _ in
                let tab = app.radioButtons[pane.tab].exists ? app.radioButtons[pane.tab] : app.buttons[pane.tab]
                XCTAssertTrue(tab.waitForExistence(timeout: 3), "Settings should have a \(pane.tab) tab")
                tab.click()
                let control = app.descendants(matching: .any)[pane.control].firstMatch
                XCTAssertTrue(control.waitForExistence(timeout: 5), "\(pane.tab) should show \(pane.control)")
            }
        }
    }
}
