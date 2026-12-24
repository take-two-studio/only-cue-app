import XCTest
@testable import OnlyCue

final class LTCFallbackTests: XCTestCase {

    private func track(_ channel: Int) -> StripedTimecodeTrack {
        StripedTimecodeTrack(
            anchorTimecode: Timecode(frameCount: 108_000, rate: .fps30),
            anchorPlaybackSeconds: 0,
            ltcChannel: channel
        )
    }

    func test_prefersDetected() {
        XCTAssertEqual(LTCFallback.resolve(detected: track(1), remembered: track(2), selection: .auto), track(1))
    }

    func test_fallsBackToRememberedWhenDetectionFails() {
        XCTAssertEqual(LTCFallback.resolve(detected: nil, remembered: track(2), selection: .auto), track(2))
    }

    func test_nilWhenBothAbsent() {
        XCTAssertNil(LTCFallback.resolve(detected: nil, remembered: nil, selection: .auto))
    }

    // MARK: The authored selection outranks the remembered track (#864)

    func test_namedChannel_ignoresATrackRememberedOnAnotherChannel() {
        XCTAssertNil(LTCFallback.resolve(detected: nil, remembered: track(0), selection: .channel(1)))
    }

    func test_namedChannel_stillFallsBackToATrackOnThatChannel() {
        XCTAssertEqual(
            LTCFallback.resolve(detected: nil, remembered: track(1), selection: .channel(1)),
            track(1)
        )
    }

    func test_noLTC_suppressesTheRememberedTrack() {
        XCTAssertNil(LTCFallback.resolve(detected: nil, remembered: track(1), selection: .none))
    }
}
