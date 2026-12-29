import XCTest

final class PlaybackSpeedUITests: OnlyCueUITestCase {

    func test_speedUpMenuItem_showsBadgeWithIncreasedRate() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        // The menu reaches only a document that is on screen.
        waitForMedia(in: app)

        clickPlaybackItem(in: app, title: "Speed Up")

        let badge = app.buttons["playbackRateBadge"]
        XCTAssertTrue(badge.appears(within: 3))
        XCTAssertEqual(badge.label, "1.1×")

        clickPlaybackItem(in: app, title: "Reset Speed")
        XCTAssertTrue(badge.disappears(within: 4))
    }

    // Popover content (slider + reset button) isn't reliably reachable through
    // macOS XCUI accessibility — SwiftUI's popover doesn't always surface its
    // children. The popover is exercised by manual verification; the menu items
    // are covered by `MenuBarReorganizationUITests` and the badge by the test above.

    private func clickPlaybackItem(in app: XCUIApplication, title: String) {
        let playbackMenu = app.menuBars.menuBarItems["Playback"]
        XCTAssertTrue(playbackMenu.appears(within: 3))
        playbackMenu.click()
        let item = app.menuItems[title]
        XCTAssertTrue(item.appears(within: 2))
        item.click()
    }
}
