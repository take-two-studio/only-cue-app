import XCTest
@testable import OnlyCue

/// Updating must not rearrange anyone's window (#875).
final class ModuleArrangementStandardTests: XCTestCase {

    private func frames(_ arrangement: ModuleArrangement, width: CGFloat = 1280) -> [ModuleKind: CGRect] {
        let groups = arrangement.frames(in: CGSize(width: width, height: 760)).groups
        return Dictionary(uniqueKeysWithValues: groups.map { ($0.front, $0.frame) })
    }

    func test_standard_showsWhatEachModeShowedBefore() {
        let shared: Set<ModuleKind> = [.media, .video, .waveform, .transport]
        XCTAssertEqual(Set(ModuleArrangement.standard(for: .cue).visible), shared.union([.clock, .cues]))
        XCTAssertEqual(Set(ModuleArrangement.standard(for: .show).visible), shared.union([.clock, .cues]))
        XCTAssertEqual(Set(ModuleArrangement.standard(for: .lyric).visible), shared.union([.lyrics]))
    }

    func test_standard_keepsTheOldColumnWidths() {
        for width: CGFloat in [1280, 1800] {
            let frames = frames(.standard(for: .cue), width: width)
            XCTAssertEqual(frames[.media]?.width, 240)
            XCTAssertEqual(frames[.cues]?.width, 360)
        }
    }

    func test_everyModuleHasAPlace_evenWhenHidden() {
        for mode in EditorMode.allCases {
            XCTAssertEqual(Set(ModuleArrangement.standard(for: mode).layout.modules), Set(ModuleKind.allCases))
        }
    }

    func test_everyStandardArrangement_isValid() {
        for mode in EditorMode.allCases {
            XCTAssertTrue(ModuleArrangement.standard(for: mode).isValid)
        }
    }

    /// Scenario: Saved workspaces are carried over
    ///   Given a workspace saved by the previous version with a 300 pt sidebar
    ///     and a hidden inspector
    ///   Then the media module is 300 pt wide and the cue list is hidden
    func test_savedPanes_carryOver() {
        let pane = PaneLayout(
            sidebarWidth: 300,
            isSidebarCollapsed: false,
            inspectorWidth: 400,
            isInspectorCollapsed: true
        )
        let arrangement = pane.arrangement(for: .cue)
        XCTAssertEqual(frames(arrangement)[.media]?.width, 300)
        XCTAssertFalse(arrangement.visible.contains(.cues))
        XCTAssertFalse(arrangement.visible.contains(.clock))

        let shown = arrangement.toggling(.cues, in: CGSize(width: 1400, height: 760))
        XCTAssertEqual(shown.flatMap { frames($0, width: 1400)[.cues]?.width }, 400, "it comes back at its old width")
    }

    /// A collapsed sidebar can have been measured as 0 pt wide.
    func test_paneWidthsBelowTheMinimum_areRaisedToIt() {
        let saved = PaneLayout(sidebarWidth: 0, isSidebarCollapsed: true, inspectorWidth: 0, isInspectorCollapsed: false)
        let converted = saved.arrangement(for: .cue)
        XCTAssertTrue(converted.isValid, "or the mode would be dropped once it is stored again")
        XCTAssertFalse(converted.visible.contains(.media))
    }

    func test_everyCombinationOfCollapsedPanes_isValid() {
        for sidebar in [true, false] {
            for inspector in [true, false] {
                let pane = PaneLayout(
                    sidebarWidth: 320,
                    isSidebarCollapsed: sidebar,
                    inspectorWidth: 400,
                    isInspectorCollapsed: inspector
                )
                let arrangement = pane.arrangement(for: .show)
                XCTAssertTrue(arrangement.isValid)
                XCTAssertEqual(arrangement.visible.contains(.media), !sidebar)
                XCTAssertEqual(arrangement.visible.contains(.cues), !inspector)
            }
        }
    }

    // MARK: - Full-Width Waveform

    func test_fullWidthWaveform_spansTheWindowInEveryMode() throws {
        let size = CGSize(width: 1280, height: 760)
        for mode in EditorMode.allCases {
            let arrangement = ModuleArrangement.fullWidthWaveform(for: mode)
            XCTAssertTrue(arrangement.isValid)
            XCTAssertTrue(arrangement.fitsEveryMac)
            let groups = arrangement.frames(in: size).groups
            let waveform = try XCTUnwrap(groups.first { $0.front == .waveform })
            XCTAssertEqual(waveform.frame.width, size.width)
        }
    }

    func test_fullWidthWaveform_inShowMode_isForReadingFromADistance() throws {
        let show = ModuleArrangement.fullWidthWaveform(for: .show)
        XCTAssertEqual(Set(show.visible), [.clock, .notes, .cues, .waveform, .transport])
        let groups = show.frames(in: CGSize(width: 1280, height: 760)).groups
        let clock = try XCTUnwrap(groups.first { $0.front == .clock }).frame
        XCTAssertGreaterThan(clock.width, 600)
        XCTAssertGreaterThan(clock.height, 180)
    }
}
