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

    /// The name and the Follow MA2 button (#898) share the module with the digits.
    @MainActor
    func test_theClockAndItsButton_fitTheModule() {
        let smallest = ModuleKind.clock.minimumSize.height - ModuleKind.headerHeight
        for size in [CGSize(width: 240, height: smallest), CGSize(width: 2000, height: 212)] {
            let content = VStack(spacing: 0) {
                ActiveMediaNameHeader(name: "Song")
                PlayheadClockHeader(engine: PlayerEngine(), fontSize: PlayheadClockHeader.fontSize(fitting: size))
            }
            .environment(\.ma2FollowPlayer, MA2FollowPlayer())
            let height = NSHostingView(rootView: content.frame(width: size.width)).fittingSize.height
            XCTAssertLessThanOrEqual(height, size.height)
        }
    }
}
