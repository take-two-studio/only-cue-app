import XCTest
@testable import OnlyCue

/// The count in the lyrics module's header (#413): placed plus unplaced lines.
final class LyricsInspectorHeaderTests: XCTestCase {

    func test_lineCountText_zero_isPluralised() {
        XCTAssertEqual(LyricsInspectorPane.lineCountText(for: 0), "0 lines")
    }

    func test_lineCountText_one_isSingular() {
        XCTAssertEqual(LyricsInspectorPane.lineCountText(for: 1), "1 line")
    }

    func test_lineCountText_many_isPluralised() {
        XCTAssertEqual(LyricsInspectorPane.lineCountText(for: 12), "12 lines")
    }
}
