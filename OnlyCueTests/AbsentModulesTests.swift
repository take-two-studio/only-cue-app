import XCTest
@testable import OnlyCue

/// Which modules give up their space because the active item has nothing for them.
@MainActor
final class AbsentModulesTests: XCTestCase {

    private let standard = ModuleArrangement.standard(for: .cue)

    private func item(_ kind: MediaKind) -> MediaItem {
        let media = MediaReference(displayName: "Clip", kind: kind, duration: 60, bookmarkData: Data())
        return MediaItem(id: UUID(), media: media, cues: [])
    }

    func test_video_needsEveryModule() {
        XCTAssertEqual(DocumentView.absentModules(for: item(.video), in: standard), [])
    }

    func test_audio_hasNoPicture() {
        XCTAssertEqual(DocumentView.absentModules(for: item(.audio), in: standard), [.video])
    }

    func test_noMedia_keepsOneModuleForTheImportPrompt() throws {
        XCTAssertEqual(DocumentView.absentModules(for: nil, in: standard), [.waveform, .transport])
        let withoutVideo = try XCTUnwrap(standard.hiding(.video))
        XCTAssertEqual(DocumentView.absentModules(for: nil, in: withoutVideo), [.transport])
    }

    func test_theWindowIsNeverLeftEmpty() {
        let onlyVideo = ModuleArrangement(standard.layout, hidden: Set(ModuleKind.allCases).subtracting([.video]))
        XCTAssertEqual(DocumentView.absentModules(for: item(.audio), in: onlyVideo), [])
    }
}
