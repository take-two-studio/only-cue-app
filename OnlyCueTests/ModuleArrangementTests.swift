import XCTest
@testable import OnlyCue

/// Moving, hiding and showing modules (#875).
final class ModuleArrangementTests: XCTestCase {

    private let window = CGSize(width: 1280, height: 760)

    private let arrangement = ModuleArrangement(.row(
        (240, .module(.media)),
        (668, .column((494, .module(.video)), (180, .module(.waveform)), (80, .module(.transport)))),
        (360, .column((116, .module(.clock)), (638, .group([.cues, .lyrics], front: .cues))))
    ))

    private func frame(
        of kind: ModuleKind,
        in arrangement: ModuleArrangement,
        size: CGSize? = nil,
        without absent: Set<ModuleKind> = []
    ) throws -> CGRect {
        try XCTUnwrap(arrangement.frames(in: size ?? window, without: absent).groups.first { $0.modules.contains(kind) }).frame
    }

    // MARK: - Placing

    func test_placingBeside_splitsTheTargetInHalf() throws {
        let result = try XCTUnwrap(arrangement.placing(.notes, at: .beside(.cues, .bottom), in: window))
        XCTAssertEqual(try frame(of: .notes, in: result).height, 316, accuracy: 0.01)
        XCTAssertGreaterThan(try frame(of: .notes, in: result).minY, try frame(of: .cues, in: result).maxY)
    }

    /// An audio item has no picture, so the waveform has the video's space too.
    func test_placingBeside_splitsWhatIsOnScreen_whileTheVideoIsAbsent() throws {
        let standard = ModuleArrangement.standard(for: .cue)
        let result = try XCTUnwrap(
            standard.placing(.notes, at: .beside(.waveform, .bottom), in: window, without: [.video])
        )
        XCTAssertEqual(try frame(of: .notes, in: result, without: [.video]).height, 334, accuracy: 0.01)
        XCTAssertEqual(try frame(of: .waveform, in: result, without: [.video]).height, 334, accuracy: 0.01)
    }

    func test_placingOnTheWindowEdge_spansTheWindow() throws {
        let result = try XCTUnwrap(arrangement.placing(.waveform, at: .windowEdge(.bottom), in: window))
        XCTAssertEqual(try frame(of: .waveform, in: result).width, 1280)
        XCTAssertEqual(try frame(of: .waveform, in: result).maxY, 760)
    }

    func test_placingAsATab_bringsItToTheFront() throws {
        let result = try XCTUnwrap(arrangement.placing(.notes, at: .tab(with: .lyrics), in: window))
        XCTAssertEqual(result.layout.group(containing: .cues)?.modules, [.cues, .lyrics, .notes])
        XCTAssertEqual(result.layout.group(containing: .cues)?.front, .notes)
    }

    func test_aTabCanBePulledOutBesideItsOwnGroup() throws {
        let result = try XCTUnwrap(arrangement.placing(.lyrics, at: .beside(.lyrics, .bottom), in: window))
        XCTAssertEqual(result.layout.group(containing: .lyrics)?.modules, [.lyrics])
        XCTAssertEqual(result.layout.group(containing: .cues)?.modules, [.cues])
    }

    func test_placesThatChangeNothing_areRefused() {
        XCTAssertNil(arrangement.placing(.media, at: .beside(.media, .left), in: window))
        XCTAssertNil(arrangement.placing(.lyrics, at: .tab(with: .cues), in: window))
        XCTAssertNil(arrangement.placing(.cues, at: .tab(with: .lyrics), in: window))
    }

    /// The lyrics share the cue list's area but are hidden, so there is no tab to
    /// pull out.
    func test_aModuleAloneOnScreen_canNotBePlacedBesideItself() {
        let standard = ModuleArrangement.standard(for: .cue)
        for edge in ModuleLayout.Edge.allCases {
            XCTAssertNil(standard.placing(.cues, at: .beside(.cues, edge), in: window))
        }
    }

    func test_placingAModuleWhereItAlreadyIs_doesNotResizeAnything() {
        let standard = ModuleArrangement.standard(for: .cue)
        XCTAssertNil(standard.placing(.cues, at: .beside(.clock, .bottom), in: window))
        XCTAssertNil(standard.placing(.video, at: .beside(.waveform, .top), in: window))
        XCTAssertNil(standard.placing(.media, at: .windowEdge(.left), in: window))
    }

    /// Alone in its column the clock fills it, which is not the size it should keep.
    func test_movingAModule_whileTheCueListIsHidden_keepsTheClocksSize() throws {
        let hidden = try XCTUnwrap(ModuleArrangement.standard(for: .cue).hiding(.cues))
        XCTAssertEqual(try frame(of: .clock, in: hidden).height, 760)
        let moved = try XCTUnwrap(hidden.placing(.media, at: .beside(.video, .right), in: window))
        let result = try XCTUnwrap(moved.showing(.cues, in: window))
        XCTAssertEqual(try frame(of: .clock, in: result).height, 116, accuracy: 0.01)
        XCTAssertEqual(try frame(of: .cues, in: result).height, 638, accuracy: 0.01)
    }

    func test_swappingTheCueListAndClock_keepsTheirSizes() throws {
        let result = try XCTUnwrap(
            ModuleArrangement.standard(for: .cue).placing(.cues, at: .beside(.clock, .top), in: window)
        )
        XCTAssertEqual(try frame(of: .clock, in: result), CGRect(x: 920, y: 644, width: 360, height: 116))
    }

    /// The space the notes leave goes to the waveform first, and is split with it.
    func test_placingBesideANeighbour_splitsTheSpaceLeftBehindToo() throws {
        let start = ModuleArrangement(
            .column((300, .module(.notes)), (368, .module(.waveform)), (80, .module(.transport)))
        )
        let result = try XCTUnwrap(start.placing(.notes, at: .beside(.waveform, .bottom), in: window))
        XCTAssertEqual(try frame(of: .notes, in: result).height, 334, accuracy: 0.01)
    }

    /// In a wide window the middle column is wider than what is stored for it.
    /// Without the waveform it no longer stretches, so its real width counts.
    func test_movingTheModuleThatStretchesAColumn_keepsTheOtherColumnsWidths() throws {
        let wide = CGSize(width: 1728, height: 1000)
        let start = try XCTUnwrap(arrangement.hiding(.video))
        let result = try XCTUnwrap(start.placing(.waveform, at: .windowEdge(.bottom), in: wide))
        XCTAssertEqual(try frame(of: .media, in: result, size: wide).width, 240, accuracy: 0.01)
        XCTAssertEqual(try frame(of: .cues, in: result, size: wide).width, 360, accuracy: 0.01)
    }

    func test_placingOnTheWindowEdge_ignoresHiddenModulesWhenMakingRoom() throws {
        let size = CGSize(width: 2406, height: 760)
        let start = ModuleArrangement(
            .row((240, .module(.media)), (1600, .module(.video)), (800, .module(.cues))),
            hidden: [.media]
        )
        let result = try XCTUnwrap(start.placing(.notes, at: .windowEdge(.right), in: size))
        XCTAssertEqual(try frame(of: .notes, in: result, size: size).width, 600, accuracy: 0.01)
        XCTAssertEqual(try frame(of: .cues, in: result, size: size).width, 598, accuracy: 0.01)
    }

    func test_theTransportNeverSharesAnArea() {
        XCTAssertNil(arrangement.placing(.transport, at: .tab(with: .cues), in: window))
        XCTAssertNil(arrangement.placing(.notes, at: .tab(with: .transport), in: window))
    }

    func test_anArrangementTooBigForASmallMac_isRefused() {
        XCTAssertNil(arrangement.placing(.notes, at: .windowEdge(.left), in: CGSize(width: 3000, height: 1400)))
    }

    // MARK: - Hiding and showing

    func test_hiding_closesTheGap() throws {
        let result = try XCTUnwrap(arrangement.hiding(.media))
        XCTAssertEqual(try frame(of: .video, in: result).width, 914)
        XCTAssertFalse(result.visible.contains(.media))
    }

    func test_theLastVisibleModule_canNotBeHidden() {
        let only = ModuleArrangement(.row((1, .module(.cues)), (1, .module(.notes))), hidden: [.notes])
        XCTAssertNil(only.hiding(.cues))
    }

    func test_togglingTwice_putsTheModuleBackExactly() throws {
        for kind in [ModuleKind.media, .video, .clock, .transport] {
            let hidden = try XCTUnwrap(arrangement.toggling(kind, in: window))
            XCTAssertFalse(hidden.isInFront(kind))
            XCTAssertEqual(hidden.toggling(kind, in: window), arrangement)
        }
    }

    func test_togglingAModuleBehindATab_bringsItToTheFront() throws {
        let result = try XCTUnwrap(arrangement.toggling(.lyrics, in: window))
        XCTAssertTrue(result.isInFront(.lyrics))
        XCTAssertTrue(result.visible.contains(.cues))
    }

    /// With the video in front of the notes and an audio item active, the notes
    /// are what is on screen.
    func test_togglingWhatShowsInPlaceOfAnAbsentModule_hidesIt() throws {
        let stacked = try XCTUnwrap(arrangement.placing(.notes, at: .tab(with: .video), in: window))
        let videoInFront = try XCTUnwrap(stacked.showing(.video, in: window))
        let result = try XCTUnwrap(videoInFront.toggling(.notes, in: window, without: [.video]))
        XCTAssertFalse(result.visible.contains(.notes))
    }

    func test_showing_whenItsPlaceNoLongerHasRoom_joinsTheLargestArea() throws {
        let notes = ModuleLayout.row((200, .module(.notes)), (1000, arrangement.layout))
        let crowded = ModuleArrangement(notes, hidden: [.notes])
        let result = try XCTUnwrap(crowded.showing(.notes, in: window))
        XCTAssertEqual(result.layout.group(containing: .notes)?.modules, [.video, .notes])
        XCTAssertTrue(result.isValid)
    }

    // MARK: - Storage

    /// Saved workspaces have to stay readable, so these names can't change.
    func test_storage_readsWhatEarlierVersionsWrote() throws {
        let json = """
        {"layout": {"tabs": {"modules": ["cues", "notes"], "front": "cues"}}, "hidden": ["notes"]}
        """
        XCTAssertEqual(
            try JSONDecoder().decode(ModuleArrangement.self, from: Data(json.utf8)),
            ModuleArrangement(.group([.cues, .notes], front: .cues), hidden: [.notes])
        )
    }

    // MARK: - Long sessions

    /// Whatever a designer does, no module is lost, repeated or squeezed.
    func test_randomSessions_neverBreakTheArrangement() throws {
        var random = SeededRandom(state: 872)
        var current = arrangement
        for step in 0..<4_000 {
            let size = CGSize(width: .random(in: 1280...2600, using: &random), height: .random(in: 700...1500, using: &random))
            let absent: Set<ModuleKind> = step.isMultiple(of: 3) ? [.video] : []
            guard let next = try randomChange(to: current, in: size, without: absent, using: &random) else { continue }
            XCTAssertTrue(next.isValid, "\(next)")
            XCTAssertTrue(Set(current.layout.modules).isSubset(of: next.layout.modules), "a module was lost")
            for group in next.frames(in: size, without: absent).groups {
                for minimum in group.modules.map(\.minimumSize) {
                    XCTAssertGreaterThan(group.frame.width, minimum.width - 0.01)
                    XCTAssertGreaterThan(group.frame.height, minimum.height - 0.01)
                }
                XCTAssertLessThan(group.frame.maxX, size.width + 0.01)
                XCTAssertLessThan(group.frame.maxY, size.height + 0.01)
            }
            current = step.isMultiple(of: 200) ? arrangement : next
        }
    }

    private func randomChange(
        to arrangement: ModuleArrangement,
        in size: CGSize,
        without absent: Set<ModuleKind>,
        using random: inout SeededRandom
    ) throws -> ModuleArrangement? {
        let kind = try XCTUnwrap(ModuleKind.allCases.randomElement(using: &random))
        let other = try XCTUnwrap(ModuleKind.allCases.randomElement(using: &random))
        let edge = try XCTUnwrap(ModuleLayout.Edge.allCases.randomElement(using: &random))
        switch Int.random(in: 0..<5, using: &random) {
        case 0: return arrangement.placing(kind, at: .tab(with: other), in: size, without: absent)
        case 1: return arrangement.placing(kind, at: .beside(other, edge), in: size, without: absent)
        case 2: return arrangement.placing(kind, at: .windowEdge(edge), in: size, without: absent)
        case 3:
            return arrangement.toggling(kind, in: size, without: absent)
        default:
            let dividers = arrangement.frames(in: size, without: absent).dividers
            guard let divider = dividers.randomElement(using: &random) else { return nil }
            let distance = CGFloat.random(in: -900...900, using: &random)
            let result = arrangement.moving(divider, by: distance)
            let allowed = min(max(distance, divider.range.lowerBound), divider.range.upperBound)
            let moved = result.frames(in: size, without: absent).dividers.first { $0.id == divider.id }
            let start = divider.axis == .row ? divider.frame.minX : divider.frame.minY
            let end = divider.axis == .row ? moved?.frame.minX : moved?.frame.minY
            XCTAssertEqual(try XCTUnwrap(end), start + allowed, accuracy: 0.1, "the gap did not follow the drag")
            return result
        }
    }
}

/// Repeatable, so a failure can be reproduced.
private struct SeededRandom: RandomNumberGenerator {
    var state: UInt64

    mutating func next() -> UInt64 {
        state &+= 0x9E37_79B9_7F4A_7C15
        var mixed = state
        mixed = (mixed ^ (mixed >> 30)) &* 0xBF58_476D_1CE4_E5B9
        mixed = (mixed ^ (mixed >> 27)) &* 0x94D0_49BB_1331_11EB
        return mixed ^ (mixed >> 31)
    }
}
