import XCTest
@testable import OnlyCue

/// The channel to exclude is decided by what the user said, not by whether
/// timecode could be decoded from it (#864).
final class LTCChannelFilterTests: XCTestCase {

    private func track(_ channel: Int) -> StripedTimecodeTrack {
        StripedTimecodeTrack(
            anchorTimecode: Timecode(frameCount: 108_000, rate: .fps30),
            anchorPlaybackSeconds: 0,
            ltcChannel: channel
        )
    }

    func test_namedChannel_isExcludedWithoutADecodedTrack() {
        for channel in 0...1 {
            XCTAssertEqual(
                LTCChannelFilter.excludedChannel(selection: .channel(channel), track: nil, channelCount: 2),
                channel
            )
        }
    }

    func test_namedChannel_isExcludedBeforeTheChannelCountIsKnown() {
        XCTAssertEqual(
            LTCChannelFilter.excludedChannel(selection: .channel(1), track: nil, channelCount: nil), 1
        )
    }

    func test_namedChannel_outranksATrackOnAnotherChannel() {
        XCTAssertEqual(
            LTCChannelFilter.excludedChannel(selection: .channel(1), track: track(0), channelCount: 2), 1
        )
    }

    func test_auto_followsTheResolvedTrack() {
        XCTAssertEqual(
            LTCChannelFilter.excludedChannel(selection: .auto, track: track(1), channelCount: 2), 1
        )
        XCTAssertNil(LTCChannelFilter.excludedChannel(selection: .auto, track: nil, channelCount: 2))
    }

    func test_noLTC_excludesNothing() {
        XCTAssertNil(LTCChannelFilter.excludedChannel(selection: .none, track: track(1), channelCount: 2))
    }

    /// Excluding a mono file's only channel would leave silence, and the mixer
    /// declines to — so nothing may claim the channel is filtered.
    func test_monoFile_excludesNothing() {
        XCTAssertNil(LTCChannelFilter.excludedChannel(selection: .channel(0), track: nil, channelCount: 1))
    }

    func test_channelTheFileDoesNotHave_excludesNothing() {
        XCTAssertNil(LTCChannelFilter.excludedChannel(selection: .channel(3), track: nil, channelCount: 2))
    }
}
