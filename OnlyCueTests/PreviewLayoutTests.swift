import XCTest
@testable import OnlyCue

final class PreviewLayoutTests: XCTestCase {

    /// The waveform and the LTC strip share this inset, which is what keeps
    /// their playheads on one line (#663).
    func test_trackContentInset_isTheSmallSpacingToken() {
        XCTAssertEqual(PreviewLayout.trackContentInset, DS.Space.sm)
    }
}
