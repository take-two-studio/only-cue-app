import XCTest
@testable import OnlyCue

/// The selected-cue menu commands act on the document directly, so they work
/// whether or not a cue list is on screen (#874).
@MainActor
final class SelectedCueActionsTests: XCTestCase {

    private func makeDocument() -> CueListDocument {
        let document = CueListDocument()
        let media = MediaReference(
            displayName: "Test.mp3",
            kind: .audio,
            duration: 60,
            bookmarkData: Data()
        )
        let item = MediaItem(id: UUID(), media: media, cues: [])
        document.model.items = [item]
        document.model.activeItemID = item.id
        for time in [10.0, 20.0] {
            CueCommands.addCueAtPlayhead(time: time, document: document, undoManager: nil)
        }
        return document
    }

    private func times(_ document: CueListDocument) -> [TimeInterval] {
        (document.model.activeItem?.cues ?? []).map(\.time).sorted()
    }

    private func perform(
        _ action: SelectedCueActions.Action,
        on document: CueListDocument,
        selecting count: Int,
        playhead: TimeInterval = 5
    ) {
        let cues = (document.model.activeItem?.cues ?? []).sorted { $0.time < $1.time }
        SelectedCueActions(
            document: document,
            selection: Set(cues.prefix(count).map(\.id)),
            playhead: playhead,
            undoManager: nil
        ).perform(action)
    }

    func test_nudge_movesTheSelectionByOneFrame() {
        let document = makeDocument()
        perform(.nudgeForward, on: document, selecting: 1)
        XCTAssertEqual(times(document)[0], 10 + 1.0 / 30, accuracy: 0.0001)
        perform(.nudgeBack, on: document, selecting: 1)
        XCTAssertEqual(times(document)[0], 10, accuracy: 0.0001)
        XCTAssertEqual(times(document)[1], 20, accuracy: 0.0001)
    }

    func test_snapToPlayhead_movesTheSelection() {
        let document = makeDocument()
        perform(.snapToPlayhead, on: document, selecting: 1, playhead: 7)
        XCTAssertEqual(times(document), [7, 20])
    }

    /// 120 BPM from 0 s: a beat every 0.5 s and a bar every 2 s.
    private func makeDocumentWithTempo() throws -> CueListDocument {
        let document = makeDocument()
        CueCommands.addCueAtPlayhead(time: 0, document: document, undoManager: nil)
        let item = try XCTUnwrap(document.model.activeItem)
        let origin = try XCTUnwrap(item.cues.min { $0.time < $1.time })
        CueCommands.setCueTempo(
            cueID: origin.id, bpm: 120, beatsPerBar: 4, item: item.id, document: document, undoManager: nil
        )
        CueCommands.retime(
            cueId: try XCTUnwrap(item.cues.first { $0.time == 10 }).id,
            to: 10.7,
            document: document,
            undoManager: nil
        )
        return document
    }

    func test_snapToBeat_movesTheSelectionToTheNearestBeat() throws {
        let document = try makeDocumentWithTempo()
        perform(.snapToBeat, on: document, selecting: 2)
        XCTAssertEqual(times(document), [0, 10.5, 20])
    }

    func test_snapToBar_movesTheSelectionToTheNearestBar() throws {
        let document = try makeDocumentWithTempo()
        perform(.snapToBar, on: document, selecting: 2)
        XCTAssertEqual(times(document), [0, 10, 20])
    }

    func test_duplicate_needsExactlyOneSelectedCue() {
        let document = makeDocument()
        perform(.duplicateAtPlayhead, on: document, selecting: 2)
        XCTAssertEqual(times(document), [10, 20])
        perform(.duplicateAtPlayhead, on: document, selecting: 1)
        XCTAssertEqual(times(document), [5, 10, 20])
    }

    func test_everyActionHasItsOwnMenuNotification() {
        let names = SelectedCueActions.Action.allCases.map(\.notification)
        XCTAssertEqual(Set(names).count, SelectedCueActions.Action.allCases.count)
    }

    func test_cueCommandGate_ignoresWindowsInTheBackground() {
        XCTAssertFalse(CueCommandGate.shouldHandle(editorMode: .cue, isFrontmost: false, openWindowCount: 2))
        XCTAssertTrue(CueCommandGate.shouldHandle(editorMode: .cue, isFrontmost: true, openWindowCount: 2))
        XCTAssertFalse(CueCommandGate.shouldHandle(editorMode: .lyric, isFrontmost: true, openWindowCount: 2))
        XCTAssertFalse(CueCommandGate.shouldHandle(editorMode: .show, isFrontmost: true, openWindowCount: 1))
    }
}
