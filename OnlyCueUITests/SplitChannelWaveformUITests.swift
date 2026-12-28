import XCTest

final class SplitChannelWaveformUITests: OnlyCueUITestCase {

    /// #720
    ///
    /// Given a document with a stereo clip, and LTC output enabled
    /// When the user chooses View → Split Channels
    /// Then the waveform switches to lanes
    /// And the LTC strip stays visible
    func test_splitChannels_showsLanes_andKeepsTheLTCStrip() throws {
        let app = launchApp(seed: .splitChannels, extraArguments: ["--ui-test-ltc-enabled"])
        let window = try waitForSeedWindow(in: app)

        app.menuBars.menuBarItems["View"].click()
        app.menuItems["Split Channels"].click()

        // The lanes appear once the file has been read.
        let lanes = window.descendants(matching: .any)["waveformLanes"].firstMatch
        XCTAssertTrue(lanes.waitForExistence(timeout: 15), "the waveform should switch to lanes")
        XCTAssertTrue(window.descendants(matching: .any)["ltcStrip"].firstMatch.exists, "the LTC strip should stay visible")
    }
}
