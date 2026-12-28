import XCTest

final class SplitChannelWaveformUITests: OnlyCueUITestCase {

    /// #720
    ///
    /// Given a document with a stereo clip
    /// When the user chooses View → Split Channels
    /// Then the waveform is drawn as separate lanes
    func test_splitChannels_drawsTheWaveformAsLanes() throws {
        let app = launchApp(seed: .splitChannels)
        let window = try waitForSeedWindow(in: app)

        app.menuBars.menuBarItems["View"].click()
        app.menuItems["Split Channels"].click()

        // The lanes appear once the file has been read.
        let lanes = window.descendants(matching: .any)["waveformLanes"].firstMatch
        XCTAssertTrue(lanes.waitForExistence(timeout: 15), "each channel should have its own lane")
    }
}
