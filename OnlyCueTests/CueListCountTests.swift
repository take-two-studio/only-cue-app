import XCTest
@testable import OnlyCue

/// The count in the cue list module's header (#408).
final class CueListCountTests: XCTestCase {

    func test_countText_isPluralised() {
        XCTAssertEqual(CueListPane.countText(for: 0), "0 cues")
        XCTAssertEqual(CueListPane.countText(for: 1), "1 cue")
        XCTAssertEqual(CueListPane.countText(for: 6), "6 cues")
    }
}
