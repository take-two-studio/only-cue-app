import XCTest
@testable import OnlyCue

/// The layout tree behind the modular workspace (#875).
final class ModuleLayoutTests: XCTestCase {

    private let window = CGSize(width: 1280, height: 760)

    private let layout = ModuleLayout.row(
        (240, .module(.media)),
        (668, .column((494, .module(.video)), (180, .module(.waveform)), (80, .module(.transport)))),
        (360, .column((116, .module(.clock)), (638, .group([.cues, .lyrics], front: .cues))))
    )

    private func frame(
        of kind: ModuleKind,
        in layout: ModuleLayout,
        size: CGSize? = nil,
        without absent: Set<ModuleKind> = []
    ) throws -> CGRect {
        try XCTUnwrap(
            layout.frames(in: size ?? window, without: absent).groups.first { $0.modules.contains(kind) }
        ).frame
    }

    // MARK: - Sizing

    func test_frames_fillTheWindowWithGapsBetween() throws {
        XCTAssertEqual(try frame(of: .media, in: layout), CGRect(x: 0, y: 0, width: 240, height: 760))
        XCTAssertEqual(try frame(of: .video, in: layout), CGRect(x: 246, y: 0, width: 668, height: 488))
        XCTAssertEqual(try frame(of: .transport, in: layout), CGRect(x: 246, y: 680, width: 668, height: 80))
        XCTAssertEqual(try frame(of: .cues, in: layout), CGRect(x: 920, y: 122, width: 360, height: 638))
    }

    func test_aWiderWindow_widensOnlyTheVideoAndWaveform() throws {
        let wide = CGSize(width: 1800, height: 760)
        XCTAssertEqual(try frame(of: .media, in: layout, size: wide).width, 240)
        XCTAssertEqual(try frame(of: .cues, in: layout, size: wide).width, 360)
        XCTAssertEqual(try frame(of: .waveform, in: layout, size: wide).width, 1188)
    }

    func test_withoutAnythingElastic_everythingScales() throws {
        let lists = ModuleLayout.row((300, .module(.media)), (300, .module(.cues)))
        XCTAssertEqual(try frame(of: .media, in: lists, size: CGSize(width: 1006, height: 700)).width, 500)
    }

    func test_aModuleWithNothingToShow_givesUpItsSpaceButKeepsItsPlace() throws {
        let audio = try frame(of: .waveform, in: layout, without: [.video])
        XCTAssertEqual(audio, CGRect(x: 246, y: 0, width: 668, height: 674))
        XCTAssertTrue(layout.contains(.video))
    }

    func test_minimumSize_addsUpAcrossSplits() {
        XCTAssertEqual(layout.minimumSize(without: []), CGSize(width: 1112, height: 422))
        XCTAssertEqual(layout.minimumSize(without: [.media]), CGSize(width: 866, height: 422))
    }

    // MARK: - Dividers

    func test_movingADivider_resizesBothSidesAndStopsAtTheMinimum() throws {
        let divider = try XCTUnwrap(layout.frames(in: window).dividers.first { $0.id == .init(path: [], index: 0) })
        XCTAssertEqual(try frame(of: .media, in: layout.moving(divider, by: 50)).width, 290)
        XCTAssertEqual(try frame(of: .media, in: layout.moving(divider, by: -50)).width, 240)
        XCTAssertEqual(try frame(of: .waveform, in: layout.moving(divider, by: 9_000)).width, 560)
    }

    func test_movingADivider_whileTheVideoIsAbsent_keepsTheVideosProportion() throws {
        let stacked = ModuleLayout.column((400, .module(.video)), (200, .module(.waveform)), (150, .module(.notes)))
        let size = CGSize(width: 1280, height: 762)
        let divider = try XCTUnwrap(stacked.frames(in: size, without: [.video]).dividers.first)
        let moved = stacked.moving(divider, by: -50)
        XCTAssertEqual(try frame(of: .notes, in: moved, size: size, without: [.video]).height, 200, accuracy: 0.01)
        let video = try frame(of: .video, in: moved, size: size).height
        let waveform = try frame(of: .waveform, in: moved, size: size).height
        XCTAssertEqual(video / waveform, 2, accuracy: 0.01)
    }

    /// Without the waveform its column stops taking up the slack, which must not
    /// change what the lengths mean.
    func test_movingADivider_withTheVideoAndWaveformHidden_followsTheDrag() throws {
        let hidden: Set<ModuleKind> = [.media, .video, .waveform]
        let divider = try XCTUnwrap(layout.frames(in: window, without: hidden).dividers.first)
        let before = try frame(of: .transport, in: layout, without: hidden).width
        let moved = layout.moving(divider, by: 10)
        XCTAssertEqual(try frame(of: .transport, in: moved, without: hidden).width, before + 10, accuracy: 0.01)
    }

    func test_theTransportHasNoDivider_becauseItsHeightIsFixed() {
        let columnDividers = layout.frames(in: window).dividers.filter { $0.id.path == [1] }
        XCTAssertEqual(columnDividers.map(\.id.index), [0])
    }

    // MARK: - Storage

    func test_storage_roundTrips() throws {
        let data = try JSONEncoder().encode(layout)
        XCTAssertEqual(try JSONDecoder().decode(ModuleLayout.self, from: data), layout)
    }

    /// Saved workspaces have to stay readable, so these names can't change.
    func test_storage_readsWhatEarlierVersionsWrote() throws {
        let json = """
        {"split": {"axis": "row", "children": [
            {"share": 240, "node": {"tabs": {"modules": ["media", "notes"], "front": "notes"}}},
            {"share": 668, "node": {"split": {"axis": "column", "children": [
                {"share": 1, "node": {"tabs": {"modules": ["video"], "front": "video"}}},
                {"share": 2, "node": {"tabs": {"modules": ["waveform"], "front": "waveform"}}},
                {"share": 80, "node": {"tabs": {"modules": ["transport"], "front": "transport"}}}]}}},
            {"share": 360, "node": {"tabs": {"modules": ["clock", "cues", "lyrics"], "front": "cues"}}}]}}
        """
        let expected = ModuleLayout.row(
            (240, .group([.media, .notes], front: .notes)),
            (668, .column((1, .module(.video)), (2, .module(.waveform)), (80, .module(.transport)))),
            (360, .group([.clock, .cues, .lyrics], front: .cues))
        )
        XCTAssertEqual(try JSONDecoder().decode(ModuleLayout.self, from: Data(json.utf8)), expected)
    }

    func test_isValid_rejectsLayoutsTheAppCannotDraw() {
        XCTAssertTrue(layout.isValid)
        XCTAssertFalse(ModuleLayout.row((1, .module(.cues)), (1, .module(.cues))).isValid, "duplicate")
        XCTAssertFalse(ModuleLayout.group([.cues], front: .notes).isValid, "front isn't in the group")
        XCTAssertFalse(ModuleLayout.group([.cues, .transport], front: .cues).isValid, "transport in a tab group")
        XCTAssertFalse(ModuleLayout.row((0, .module(.cues)), (1, .module(.notes))).isValid, "empty share")
    }
}
