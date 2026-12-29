import XCTest

/// The waits every other suite relies on (#909). Launches no app.
final class WaitingUITests: XCTestCase {

    func test_waitUntil_returnsAtOnce_whenAlreadyTrue() {
        let took = seconds { XCTAssertTrue(waitUntil(within: 5) { true }) }
        XCTAssertLessThan(took, 0.5)
    }

    func test_waitUntil_seesAChangeSoonAfterIt() {
        let start = Date()
        let took = seconds { XCTAssertTrue(waitUntil(within: 5) { Date().timeIntervalSince(start) > 0.2 }) }
        XCTAssertLessThan(took, 0.6)
    }

    func test_waitUntil_givesUp() {
        let took = seconds { XCTAssertFalse(waitUntil(within: 0.2) { false }) }
        XCTAssertGreaterThanOrEqual(took, 0.2)
    }

    /// One slow check can use up the whole time, and the answer may be yes by then.
    func test_waitUntil_checksOnceMoreAtTheDeadline() {
        var checks = 0
        let found = waitUntil(within: 0.1) {
            checks += 1
            if checks == 1 { Thread.sleep(forTimeInterval: 0.2) }
            return checks == 2
        }
        XCTAssertTrue(found)
    }

    func test_holds_failsAsSoonAsItChanges() {
        let start = Date()
        let took = seconds { XCTAssertFalse(holds(for: 5) { Date().timeIntervalSince(start) < 0.2 }) }
        XCTAssertLessThan(took, 1)
    }

    func test_holds_lastsTheWholeTime() {
        let took = seconds { XCTAssertTrue(holds(for: 0.3) { true }) }
        XCTAssertGreaterThanOrEqual(took, 0.3)
    }

    private func seconds(_ body: () -> Void) -> TimeInterval {
        let start = Date()
        body()
        return Date().timeIntervalSince(start)
    }
}
