import XCTest

/// Verifies the B+ `TransportControls` renders visible playback controls when
/// media is loaded — the gap the Quiet Pro redesign closes (the old
/// `TransportBar` had no on-screen play/step controls).
final class TransportControlsUITests: OnlyCueUITestCase {

    /// Given a document with media
    /// Then the transport shows its controls at the bottom of the window
    /// And the play button can be clicked
    func test_transport_showsItsControls_atTheBottom_andPlays() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let play = app.buttons["transportPlayPause"]
        XCTAssertTrue(play.appears(within: 15), "play/pause control should render when media is loaded")

        XCTContext.runActivity(named: "Every control is there") { _ in
            XCTAssertTrue(app.buttons["transportPrevCue"].exists, "previous-cue control missing")
            XCTAssertTrue(app.buttons["transportNextCue"].exists, "next-cue control missing")
            // Song navigation (#753) flanks the cue controls.
            XCTAssertTrue(app.buttons["transportPrevSong"].exists, "previous-song control missing")
            XCTAssertTrue(app.buttons["transportNextSong"].exists, "next-song control missing")
            XCTAssertTrue(app.staticTexts["currentTimeReadout"].exists, "current-time readout missing")
        }

        // Figma 318:1309/318:1249: the transport is a thin row pinned to the bottom
        // of the center pane. It previously floated ~60pt above the bottom because
        // invisible keyboard-shortcut hosts added VStack spacing below it (#514).
        XCTContext.runActivity(named: "The transport is at the bottom") { _ in
            let transport = app.descendants(matching: .any)
                .matching(identifier: "transportControls").firstMatch
            XCTAssertTrue(transport.appears(within: 15), "transport bar should render")
            let bottom = transport.settledFrame().maxY
            let gapBelow = app.windows.firstMatch.frame.maxY - bottom
            XCTAssertLessThan(
                gapBelow,
                transport.frame.height,
                "transport should sit at the bottom of the window, not float above it "
                    + "(gapBelow=\(gapBelow), barHeight=\(transport.frame.height))"
            )
        }

        XCTContext.runActivity(named: "Play can be clicked") { _ in
            XCTAssertTrue(play.isHittable, "play/pause control should be clickable")
            play.click()
        }
    }
}
