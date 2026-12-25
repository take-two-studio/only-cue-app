import XCTest
@testable import OnlyCue

final class PlayheadClockSizeTests: XCTestCase {

    func test_inItsUsualPlace_theClockIsTheUsualSize() {
        let content = CGSize(width: 360, height: ModuleKind.clock.minimumSize.height - ModuleKind.headerHeight)
        XCTAssertEqual(PlayheadClockHeader.fontSize(fitting: content), PlayheadClockHeader.standardFontSize)
    }

    func test_moreRoom_makesTheDigitsLarger_untilOneSideIsFull() {
        XCTAssertGreaterThan(PlayheadClockHeader.fontSize(fitting: CGSize(width: 880, height: 212)), 80)
        XCTAssertEqual(
            PlayheadClockHeader.fontSize(fitting: CGSize(width: 880, height: 88)),
            PlayheadClockHeader.standardFontSize
        )
    }
}
