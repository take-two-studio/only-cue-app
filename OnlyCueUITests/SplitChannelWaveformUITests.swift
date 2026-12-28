import XCTest

final class SplitChannelWaveformUITests: OnlyCueUITestCase {

    /// #720
    ///
    /// Given a stereo clip and Split Channels turned on
    /// When the document opens
    /// Then the waveform is drawn as separate lanes
    func test_splitChannels_drawsTheWaveformAsLanes() throws {
        let app = launchApp(seed: .splitChannels, extraArguments: ["-splitWaveformChannels", "1"])
        let window = try waitForSeedWindow(in: app)

        // The lanes appear once the file has been read.
        let lanes = window.descendants(matching: .any)["waveformLanes"].firstMatch
        XCTAssertTrue(lanes.waitForExistence(timeout: 15), "each channel should have its own lane")
    }
}
