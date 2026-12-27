import XCTest
@testable import OnlyCue

/// #852 — a marker can be deleted while it is still being dragged, so letting go
/// of it must not select or seek to a cue that is gone.
final class CueMarkerReleaseTests: XCTestCase {

    func test_shortPress_isATap() {
        XCTAssertEqual(CueMarkersOverlay.release(translationWidth: 1, cueExists: true, isDragging: false), .tap)
    }

    func test_dragPastTheThreshold_moves() {
        XCTAssertEqual(CueMarkersOverlay.release(translationWidth: 40, cueExists: true, isDragging: true), .move)
    }

    func test_deletedCue_isIgnoredHoweverFarItMoved() {
        XCTAssertEqual(CueMarkersOverlay.release(translationWidth: 1, cueExists: false, isDragging: false), .ignore)
        XCTAssertEqual(CueMarkersOverlay.release(translationWidth: 40, cueExists: false, isDragging: true), .ignore)
    }

    /// Deleting the grabbed cue drops the drag; undoing before the release
    /// brings the cue back, but not the drag.
    func test_longPressWithoutADrag_isIgnored_notATap() {
        XCTAssertEqual(CueMarkersOverlay.release(translationWidth: 40, cueExists: true, isDragging: false), .ignore)
    }
}
