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

    func staysAbsent(for duration: TimeInterval) -> Bool {
        holds(for: duration) { !exists }
    }
}
