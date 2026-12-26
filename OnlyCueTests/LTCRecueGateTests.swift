import XCTest
@testable import OnlyCue

/// #898 — when a playhead move means the LTC generator has to start over.
final class LTCRecueGateTests: XCTestCase {

    private var gate = LTCRecueGate()

    func test_normalPlaybackAndSmallSeeks_keepTheGeneratorRunning() {
        XCTAssertFalse(gate.needsRecue(from: 20, to: 20.1, jumpCount: 0))
        XCTAssertFalse(gate.needsRecue(from: 20, to: 21, jumpCount: 0))
    }

    func test_longSeeksEitherWay_recue() {
        XCTAssertTrue(gate.needsRecue(from: 20, to: 21.1, jumpCount: 0))
        XCTAssertTrue(gate.needsRecue(from: 20, to: 5, jumpCount: 0))
    }

    /// The echo guard lets a Go to a cue 0.8 s away through.
    func test_aConsoleJump_recuesOnceHoweverShort() {
        XCTAssertTrue(gate.needsRecue(from: 20, to: 20.8, jumpCount: 1))
        XCTAssertFalse(gate.needsRecue(from: 20.8, to: 20.9, jumpCount: 1))
    }

    /// The generator started at the landing: over again would be a dropout.
    func test_aJumpBeforeTheGeneratorStarted_doesNotRecue() {
        gate.started(jumpCount: 1)
        XCTAssertFalse(gate.needsRecue(from: 12, to: 12.1, jumpCount: 1))
        XCTAssertTrue(gate.needsRecue(from: 12.1, to: 12.9, jumpCount: 2))
    }
}
