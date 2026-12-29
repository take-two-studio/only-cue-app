import XCTest

// XCTest's own waits look for the first time only after a full second, which cost the
// suite about four minutes a run (#909). These look at once, then every 0.05 s.
//
// A check that something does *not* happen needs time to be wrong in: use `holds` or
// `staysAbsent`, not a bare `XCTAssertFalse(element.exists)`.

/// True as soon as `condition` is; false if it still is not after `timeout`.
func waitUntil(within timeout: TimeInterval, _ condition: () -> Bool) -> Bool {
    let deadline = Date().addingTimeInterval(timeout)
    while Date() < deadline {
        if condition() { return true }
        Thread.sleep(forTimeInterval: 0.05)
    }
    return condition()
}

/// True if `condition` stays true for the whole `duration`; false as soon as it is not.
func holds(for duration: TimeInterval, _ condition: () -> Bool) -> Bool {
    !waitUntil(within: duration) { !condition() }
}

extension XCUIApplication {

    /// The text field that has the keyboard. A field is on screen a moment before it
    /// takes the keyboard, and keys typed in between go to the window.
    var focusedField: XCUIElement { withKeyboard(textFields) }

    /// The window that has the keyboard, for the same reason.
    var focusedWindow: XCUIElement { withKeyboard(windows) }

    private func withKeyboard(_ query: XCUIElementQuery) -> XCUIElement {
        query.matching(NSPredicate(format: "hasKeyboardFocus == true")).firstMatch
    }
}

extension XCUIElement {

    func appears(within timeout: TimeInterval) -> Bool {
        waitUntil(within: timeout) { exists }
    }

    func disappears(within timeout: TimeInterval) -> Bool {
        waitUntil(within: timeout) { !exists }
    }

    func shows(_ text: String, within timeout: TimeInterval) -> Bool {
        waitUntil(within: timeout) { exists && value as? String == text }
    }

    /// The frame once it has stopped changing.
    func settledFrame() -> CGRect {
        var settled = frame
        let stopped = waitUntil(within: 5) {
            settled = frame
            return holds(for: 0.3) { frame == settled }
        }
        XCTAssertTrue(stopped, "\(self) is still moving")
        return settled
    }

    /// A picture taken once drawing has finished, such as a waveform that fills in.
    /// Something that never rests, like a blinking caret, costs the full 5 s.
    func settledScreenshot() -> XCUIScreenshot {
        var last = screenshot()
        _ = waitUntil(within: 5) {
            let earlier = last.pngRepresentation
            Thread.sleep(forTimeInterval: 0.3)
            last = screenshot()
            return last.pngRepresentation == earlier
        }
        return last
    }

    func staysAbsent(for duration: TimeInterval) -> Bool {
        holds(for: duration) { !exists }
    }
}
