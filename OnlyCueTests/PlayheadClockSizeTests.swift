import SwiftUI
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

    /// The Follow MA2 button (#898) has to fit the module at its smallest.
    @MainActor
    func test_theClockAndItsButton_fitTheSmallestModule() {
        let content = VStack(spacing: 0) {
            ActiveMediaNameHeader(name: "Song")
            PlayheadClockHeader(engine: PlayerEngine())
        }
        .environment(\.ma2FollowPlayer, MA2FollowPlayer())
        let height = NSHostingView(rootView: content.frame(width: 240)).fittingSize.height
        XCTAssertLessThanOrEqual(height, ModuleKind.clock.minimumSize.height - ModuleKind.headerHeight)
    }

    func test_enlargedDigits_leaveRoomForTheNameAndTheButton() {
        let size = CGSize(width: 2000, height: 212)
        XCTAssertLessThanOrEqual(PlayheadClockHeader.fontSize(fitting: size) * 1.2 + 68, size.height)
    }
}
