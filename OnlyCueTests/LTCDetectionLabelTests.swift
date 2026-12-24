import XCTest
@testable import OnlyCue

/// The Edit Media sheet's LTC wording (#864). Expectations go through
/// `String(localized:)` so the suite passes whatever language the Mac runs in.
final class LTCDetectionLabelTests: XCTestCase {

    private let track = StripedTimecodeTrack(
        anchorTimecode: Timecode(frameCount: 108_000, rate: .fps30),
        anchorPlaybackSeconds: 0,
        ltcChannel: 1
    )

    func test_stereoChannels_areLeftAndRight() {
        XCTAssertEqual(LTCDetectionLabel.channelName(0, channelCount: 2), String(localized: "Left"))
        XCTAssertEqual(LTCDetectionLabel.channelName(1, channelCount: 2), String(localized: "Right"))
    }

    func test_otherLayouts_areNumbered() {
        XCTAssertEqual(LTCDetectionLabel.channelName(0, channelCount: 1), String(localized: "Channel \(1)"))
        XCTAssertEqual(LTCDetectionLabel.channelName(1, channelCount: 8), String(localized: "Channel \(2)"))
    }

    func test_auto_namesWhatItFound() {
        XCTAssertEqual(LTCDetectionLabel.auto(detected: nil, channelCount: 2), String(localized: "Auto"))
        XCTAssertEqual(
            LTCDetectionLabel.auto(detected: 1, channelCount: 2),
            String(localized: "Auto (detected: \(String(localized: "Right")))")
        )
    }

    func test_undecodableNamedChannel_saysItIsFiltered() {
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .channel(1), filteredChannel: 1, channelCount: 2
            ),
            String(localized: "Right channel filtered · no readable timecode")
        )
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .channel(0), filteredChannel: 0, channelCount: 2
            ),
            String(localized: "Left channel filtered · no readable timecode")
        )
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .channel(3), filteredChannel: 3, channelCount: 8
            ),
            String(localized: "Channel \(4) filtered · no readable timecode")
        )
    }

    func test_undecodableNamedChannel_thatIsNotFiltered_doesNotClaimToBe() {
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .channel(1), filteredChannel: nil, channelCount: 2
            ),
            String(localized: "No readable timecode")
        )
    }

    func test_autoWithoutAMatch_isNotFound() {
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .auto, filteredChannel: nil, channelCount: 2
            ),
            String(localized: "Not found")
        )
    }

    func test_noLTC_saysSo() {
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: nil, isRemembered: false, selection: .none, filteredChannel: nil, channelCount: 2
            ),
            String(localized: "No LTC")
        )
    }

    func test_decodedTrack_namesItsSourceChannelAndTimecode() {
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: track, isRemembered: false, selection: .auto, filteredChannel: 1, channelCount: 2
            ),
            String(localized: "Detected · \(String(localized: "Right")) · \("01:00:00:00")")
        )
        XCTAssertEqual(
            LTCDetectionLabel.status(
                track: track, isRemembered: true, selection: .auto, filteredChannel: 1, channelCount: 2
            ),
            String(localized: "Remembered · \(String(localized: "Right")) · \("01:00:00:00")")
        )
    }
}
