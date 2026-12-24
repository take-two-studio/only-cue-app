import XCTest
@testable import OnlyCue

final class LTCBadgeLabelTests: XCTestCase {

    // MARK: Channel-name mapping

    func test_channel1_containsR() {
        let label = LTCBadgeLabel.text(channel: 1, startTimecode: "01:00:00:00", isFiltered: true)
        XCTAssertTrue(label.contains("R"), "expected 'R' in \"\(label)\"")
        XCTAssertTrue(label.contains("LTC"), "expected 'LTC' in \"\(label)\"")
        XCTAssertTrue(label.contains("muted"), "expected 'muted' in \"\(label)\"")
        XCTAssertTrue(label.contains("01:00:00:00"), "expected timecode in \"\(label)\"")
    }

    func test_channel0_containsL() {
        let label = LTCBadgeLabel.text(channel: 0, startTimecode: "01:00:00:00", isFiltered: true)
        XCTAssertTrue(label.contains("L"), "expected 'L' in \"\(label)\"")
        XCTAssertTrue(label.contains("LTC"), "expected 'LTC' in \"\(label)\"")
        XCTAssertTrue(label.contains("muted"), "expected 'muted' in \"\(label)\"")
        XCTAssertTrue(label.contains("01:00:00:00"), "expected timecode in \"\(label)\"")
    }

    func test_channel2_containsCh3() {
        let label = LTCBadgeLabel.text(channel: 2, startTimecode: "02:30:15:12", isFiltered: true)
        XCTAssertTrue(label.contains("Ch 3"), "expected 'Ch 3' in \"\(label)\"")
        XCTAssertTrue(label.contains("LTC"), "expected 'LTC' in \"\(label)\"")
        XCTAssertTrue(label.contains("muted"), "expected 'muted' in \"\(label)\"")
        XCTAssertTrue(label.contains("02:30:15:12"), "expected timecode in \"\(label)\"")
    }

    // MARK: Edge cases

    func test_channel3_containsCh4() {
        let label = LTCBadgeLabel.text(channel: 3, startTimecode: "00:00:00:00", isFiltered: true)
        XCTAssertTrue(label.contains("Ch 4"), "expected 'Ch 4' in \"\(label)\"")
    }

    // MARK: Filtered without readable timecode, and unfiltered (#864)

    func test_filteredWithoutTimecode_namesOnlyTheChannel() {
        XCTAssertEqual(LTCBadgeLabel.text(channel: 1, startTimecode: nil, isFiltered: true), "R = LTC (muted)")
    }

    func test_unfiltered_doesNotClaimToBeMuted() {
        XCTAssertEqual(
            LTCBadgeLabel.text(channel: 1, startTimecode: "01:00:00:00", isFiltered: false),
            "R = LTC · 01:00:00:00"
        )
    }
}
