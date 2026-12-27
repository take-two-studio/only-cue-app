import XCTest
@testable import OnlyCue

/// #852 — deleting a multi-cue selection is one command and one undo step,
/// whichever path asked for it (⌫ or the row's context menu).
@MainActor
final class CueCommandsDeleteSelectedTests: XCTestCase {

    func test_deleteSelected_removesOnlyTheSelectedCues() {
        let document = makeDocument()
        let ids = activeCues(document).map(\.id)

        CueCommands.deleteSelected([ids[0], ids[2]], document: document, undoManager: makeUndoManager())

        XCTAssertEqual(activeCues(document).map(\.id), [ids[1]])
    }

    func test_deleteSelected_isOneUndoStep() {
        let document = makeDocument()
        let undo = makeUndoManager()
        let before = activeCues(document)

        CueCommands.deleteSelected(Set(before.map(\.id)), document: document, undoManager: undo)
        XCTAssertTrue(activeCues(document).isEmpty)

        undo.undo()
        XCTAssertEqual(activeCues(document), before)
        XCTAssertFalse(undo.canUndo, "one undo must bring the whole selection back")
    }

    func test_deleteSelected_withNothingToDelete_registersNoUndo() {
        let document = makeDocument()
        let undo = makeUndoManager()

        CueCommands.deleteSelected([], document: document, undoManager: undo)
        CueCommands.deleteSelected([UUID()], document: document, undoManager: undo)

        XCTAssertEqual(activeCues(document).count, 3)
        XCTAssertFalse(undo.canUndo)
    }

    // MARK: - What a row's context menu acts on

    func test_contextTargets_insideTheSelection_isTheWholeSelection() {
        let clicked = UUID()
        let other = UUID()

        XCTAssertEqual(CueListPane.contextTargets(clicked: clicked, selection: [clicked, other]), [clicked, other])
    }

    func test_contextTargets_outsideTheSelection_isTheClickedRowAlone() {
        let clicked = UUID()

        XCTAssertEqual(CueListPane.contextTargets(clicked: clicked, selection: [UUID(), UUID()]), [clicked])
    }

    // MARK: - Fixtures

    private func makeDocument() -> CueListDocument {
        let doc = CueListDocument()
        let typeID = doc.model.cuePointTypes[0].id
        let cues = (1...3).map { index in
            Cue(
                id: UUID(),
                typeID: typeID,
                cueNumber: nil,
                name: "cue \(index)",
                time: TimeInterval(index),
                notes: "",
                fadeTime: .zero
            )
        }
        let item = MediaItem(
            id: UUID(),
            media: MediaReference(displayName: "test.wav", kind: .audio, duration: 120, bookmarkData: Data([0x00])),
            cues: cues
        )
        doc.model.items = [item]
        doc.model.activeItemID = item.id
        return doc
    }

    private func activeCues(_ doc: CueListDocument) -> [Cue] {
        doc.model.activeItem?.cues ?? []
    }

    private func makeUndoManager() -> UndoManager {
        let undo = UndoManager()
        undo.groupsByEvent = false
        return undo
    }
}
