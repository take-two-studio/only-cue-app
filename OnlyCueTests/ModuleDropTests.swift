import XCTest
@testable import OnlyCue

/// From the pointer's position to where a dragged module would land (#877).
final class ModuleDropTests: XCTestCase {

    private let window = CGSize(width: 1280, height: 760)
    private let arrangement = ModuleArrangement.standard(for: .cue)

    private func drop(_ kind: ModuleKind, _ x: CGFloat, _ y: CGFloat) -> ModuleDrop? {
        arrangement.drop(of: kind, at: CGPoint(x: x, y: y), in: window)
    }

    // The cue list is at x 920...1280, y 122...760, and the video at x 246...914.

    func test_theMiddleOfAModule_makesATab() {
        XCTAssertEqual(drop(.media, 1100, 440)?.destination, .tab(with: .cues))
    }

    func test_theHeaderOfAModule_makesATab() {
        XCTAssertEqual(drop(.media, 1100, 130)?.destination, .tab(with: .cues))
    }

    func test_nearAnEdgeOfAModule_splitsIt() throws {
        let below = try XCTUnwrap(drop(.media, 1100, 700))
        XCTAssertEqual(below.destination, .beside(.cues, .bottom))
        XCTAssertEqual(below.highlight, CGRect(x: 920, y: 441, width: 360, height: 319))
        XCTAssertEqual(drop(.media, 940, 440)?.destination, .beside(.cues, .left))
    }

    func test_theEdgeOfTheWindow_usesTheWholeSide() throws {
        let bottom = try XCTUnwrap(drop(.waveform, 600, 755))
        XCTAssertEqual(bottom.destination, .windowEdge(.bottom))
        XCTAssertEqual(bottom.highlight, CGRect(x: 0, y: 570, width: 1280, height: 190))
    }

    func test_theTransport_neverMakesATab() {
        XCTAssertEqual(drop(.transport, 1100, 500)?.destination, .beside(.cues, .bottom))
        XCTAssertEqual(drop(.media, 580, 700)?.destination, .beside(.transport, .top))
    }

    func test_aPlaceWithoutRoom_isShownButHasNoResult() throws {
        let beside = try XCTUnwrap(drop(.cues, 260, 250))
        XCTAssertEqual(beside.destination, .beside(.video, .left))
        XCTAssertNotNil(beside.result)

        // Three wide modules next to each other need more than 1280 pt.
        let wide = ModuleArrangement(.row(
            (560, .module(.transport)),
            (420, .module(.waveform)),
            (240, .column((1, .module(.video)), (1, .module(.notes))))
        ))
        let blocked = try XCTUnwrap(wide.drop(of: .notes, at: CGPoint(x: 5, y: 300), in: window))
        XCTAssertEqual(blocked.destination, .windowEdge(.left))
        XCTAssertNil(blocked.result)
    }

    func test_overItselfOrOutsideTheWindow_nothingHappens() {
        XCTAssertNil(drop(.cues, 1100, 440))
        XCTAssertNil(drop(.cues, 1400, 440))
        for (x, y) in [(1100, 740), (930, 440), (1100, 160), (1260, 440)] as [(CGFloat, CGFloat)] {
            XCTAssertNil(drop(.cues, x, y), "near its own edge, with only hidden modules in the same area")
        }
    }

    /// The media header touches the top of the window, where a slip while
    /// clicking would otherwise move the module across the whole window.
    func test_onItsOwnHeader_nothingHappens_evenAtTheEdgeOfTheWindow() {
        XCTAssertNil(drop(.media, 100, 5))
        XCTAssertEqual(drop(.media, 600, 5)?.destination, .windowEdge(.top))
    }

    func test_theLabel_staysInTheWindow() {
        let label = CGSize(width: 120, height: 24)
        let near = ModuleDrop.labelOrigin(at: CGPoint(x: 100, y: 100), size: label, in: window)
        XCTAssertEqual(near, CGPoint(x: 112, y: 112))
        let corner = ModuleDrop.labelOrigin(at: CGPoint(x: 1275, y: 755), size: label, in: window)
        XCTAssertLessThanOrEqual(corner.x + label.width, window.width)
        XCTAssertLessThanOrEqual(corner.y + label.height, window.height)
    }

    func test_inAGap_theNearestModuleIsUsed() {
        XCTAssertNotNil(drop(.cues, 243, 300))
    }
}
