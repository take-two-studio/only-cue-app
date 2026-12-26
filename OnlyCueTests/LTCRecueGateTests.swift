import XCTest
@testable import OnlyCue

/// #898 — when a playhead move means the LTC generator has to start over.
final class LTCRecueGateTests: XCTestCase {

    func test_normalPlaybackAndSmallSeeks_keepTheGeneratorRunning() {
        XCTAssertFalse(LTCRecueGate.needsRecue(from: 20, to: 20.1, isJump: false))
        XCTAssertFalse(LTCRecueGate.needsRecue(from: 20, to: 21, isJump: false))
    }

    func test_longSeeksEitherWay_recue() {
        XCTAssertTrue(LTCRecueGate.needsRecue(from: 20, to: 21.1, isJump: false))
        XCTAssertTrue(LTCRecueGate.needsRecue(from: 20, to: 5, isJump: false))
    }

    /// The echo guard lets a Go to a cue 0.8 s away through.
    func test_aConsoleJump_recuesHoweverShort() {
        XCTAssertTrue(LTCRecueGate.needsRecue(from: 20, to: 20.8, isJump: true))
    }
}
