import XCTest
@testable import OnlyCue

/// #912 — during a show, a stray click on another song must not cut off the one
/// that is playing.
final class MediaListGateTests: XCTestCase {

    func test_showMode_whilePlaying_keepsTheSong() {
        XCTAssertFalse(MediaListGate.allowsActivation(editorMode: .show, isPlaying: true))
    }

    func test_showMode_whilePaused_switchesSongs() {
        XCTAssertTrue(MediaListGate.allowsActivation(editorMode: .show, isPlaying: false))
    }

    func test_editingModes_alwaysSwitchSongs() {
        for mode in [EditorMode.cue, .lyric] {
            for isPlaying in [true, false] {
                XCTAssertTrue(
                    MediaListGate.allowsActivation(editorMode: mode, isPlaying: isPlaying),
                    "\(mode), playing: \(isPlaying)"
                )
            }
        }
    }
}
