import XCTest

/// #914 — a clip's start timecode has to survive a project frame rate change,
/// as the Timecode Settings sheet shows it, and the clock follows the new rate.
final class TimecodeRateChangeUITests: OnlyCueUITestCase {

    func test_rateChange_keepsTheStart_andOneUndoRestoresBoth() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let window = try waitForSeedWindow(in: app)

        app.menuBars.menuBarItems["Tools"].click()
        app.menuItems["Timecode Settings…"].click()
        let picker = window.popUpButtons["timecodeFrameratePicker"]
        XCTAssertTrue(picker.waitForExistence(timeout: 5))
        let start = window.textFields["startTimecodeField"].firstMatch
        XCTAssertTrue(start.waitForExistence(timeout: 5))
        XCTAssertEqual(picker.value as? String, "30 fps (non-drop)")
        // Next to the clock, which reads the same frame rate.
        let caption = window.staticTexts["playheadFramerateCaption"]

        start.click()
        start.typeKey("a", modifierFlags: .command)
        start.typeText("01:00:00:29\r")

        picker.click()
        app.menuItems["25 fps"].click()
        expect(start, "01:00:00:24")
        expect(caption, "25 fps")

        app.typeKey("z", modifierFlags: .command)
        expect(picker, "30 fps (non-drop)")
        expect(start, "01:00:00:29")
        expect(caption, "30 fps")
    }

    private func expect(_ element: XCUIElement, _ value: String, line: UInt = #line) {
        let matches = NSPredicate(format: "value == %@", value)
        let result = XCTWaiter().wait(for: [expectation(for: matches, evaluatedWith: element)], timeout: 5)
        XCTAssertEqual(result, .completed, "expected \(value), got \(element.value ?? "nil")", line: line)
    }
}
