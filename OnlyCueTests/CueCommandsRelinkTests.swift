import XCTest
@testable import OnlyCue

/// #577 — "Relink media" must repoint an existing media item at a newly chosen
/// file (preserving its id, cues, lyrics, timecode), not import a new item.
/// These pin the pure command/model seam; the bookmark + AVURLAsset boundary
/// and the picker wiring are verified by a manual run.
@MainActor
final class CueCommandsRelinkTests: XCTestCase {

    private func makeCue() -> Cue {
        Cue(id: UUID(), typeID: UUID(), cueNumber: 1, name: "Hit", time: 5, notes: "", fadeTime: .zero)
    }

    private func makeItem(
        name: String,
        cues: [Cue],
        startTimecodeFrames: Int = 0,
        ltcMuted: Bool = false,
        alternateName: String? = nil
    ) -> MediaItem {
        MediaItem(
            id: UUID(),
            media: MediaReference(displayName: name, kind: .audio, duration: 60, bookmarkData: Data([0x00])),
            cues: cues,
            startTimecodeFrames: startTimecodeFrames,
            ltcMuted: ltcMuted,
            alternateName: alternateName
        )
    }

    private func makeDocument(items: [MediaItem]) -> CueListDocument {
        let doc = CueListDocument()
        doc.model.items = items
        doc.model.activeItemID = items.first?.id
        return doc
    }

    func test_relink_repointsExistingItem_preservingIdAndCues() {
        let cue = makeCue()
        let item = makeItem(
            name: "old.wav",
            cues: [cue],
            startTimecodeFrames: 600,
            ltcMuted: true,
            alternateName: "Intro"
        )
        let doc = makeDocument(items: [item])
        let newMedia = MediaReference(displayName: "new.wav", kind: .audio, duration: 90, bookmarkData: Data([0x01, 0x02]))

        CueCommands.relinkMedia(itemID: item.id, to: newMedia, in: doc, undoManager: nil)

        XCTAssertEqual(doc.model.items.count, 1, "Relink must not create a new item")
        XCTAssertEqual(doc.model.items[0].id, item.id, "Item identity must be preserved")
        XCTAssertEqual(doc.model.items[0].cues.map(\.id), [cue.id], "Cues must be preserved")
        XCTAssertEqual(doc.model.items[0].media, newMedia, "Media reference must be replaced")
        // Non-media item fields must survive a relink untouched.
        XCTAssertEqual(doc.model.items[0].startTimecodeFrames, 600)
        XCTAssertTrue(doc.model.items[0].ltcMuted)
        XCTAssertEqual(doc.model.items[0].alternateName, "Intro")
    }

    func test_relink_isUndoable() {
        let item = makeItem(name: "old.wav", cues: [])
        let oldMedia = item.media
        let doc = makeDocument(items: [item])
        let undo = UndoManager()
        let newMedia = MediaReference(displayName: "new.mov", kind: .video, duration: 90, bookmarkData: Data([0x09]))

        CueCommands.relinkMedia(itemID: item.id, to: newMedia, in: doc, undoManager: undo)
        XCTAssertEqual(doc.model.items[0].media, newMedia)

        undo.undo()
        XCTAssertEqual(doc.model.items[0].media, oldMedia, "Undo must restore the prior media reference")
    }

    func test_relink_unknownID_isNoOp() {
        let item = makeItem(name: "old.wav", cues: [])
        let doc = makeDocument(items: [item])
        let newMedia = MediaReference(displayName: "new.wav", kind: .audio, duration: 90, bookmarkData: Data([0x07]))

        CueCommands.relinkMedia(itemID: UUID(), to: newMedia, in: doc, undoManager: nil)

        XCTAssertEqual(doc.model.items.count, 1)
        XCTAssertEqual(doc.model.items[0].media.displayName, "old.wav")
    }

    // MARK: - Bundle paths recorded by an export (#907)

    /// Undo would not move the exported files back, so it keeps their paths.
    func test_undoAndRedo_keepBundlePathsRecordedSince() {
        let item = makeItem(name: "a.wav", cues: [])
        let doc = makeDocument(items: [item])
        let undo = UndoManager()
        CueCommands.renameItem(id: item.id, to: "b.wav", document: doc, undoManager: undo)
        CueCommands.recordBundlePaths([item.id: "media/b.wav"], in: doc)

        undo.undo()
        XCTAssertEqual(doc.model.items[0].media.displayName, "a.wav")
        XCTAssertEqual(doc.model.items[0].media.bundlePath, "media/b.wav")

        undo.redo()
        XCTAssertEqual(doc.model.items[0].media.displayName, "b.wav")
        XCTAssertEqual(doc.model.items[0].media.bundlePath, "media/b.wav")
    }

    /// Deleting a type and importing a cue list restore whole items as well.
    func test_undoAndRedoDeleteType_keepBundlePathsRecordedSince() {
        let item = makeItem(name: "a.wav", cues: [])
        let doc = makeDocument(items: [item])
        let kept = CuePointType(id: UUID(), name: "Kept", colorHex: "#FFA94D")
        let deleted = CuePointType(id: UUID(), name: "Deleted", colorHex: "#4ECDC4")
        doc.model.cuePointTypes = [kept, deleted]
        let undo = UndoManager()
        CueCommands.removeCuePointType(id: deleted.id, reassignTo: kept.id, document: doc, undoManager: undo)
        CueCommands.recordBundlePaths([item.id: "media/a.wav"], in: doc)

        undo.undo()
        XCTAssertEqual(doc.model.cuePointTypes, [kept, deleted])
        XCTAssertEqual(doc.model.items[0].media.bundlePath, "media/a.wav")

        undo.redo()
        XCTAssertEqual(doc.model.cuePointTypes, [kept])
        XCTAssertEqual(doc.model.items[0].media.bundlePath, "media/a.wav")
    }

    /// The recorded path belongs to the new file, not to the one undo returns to.
    func test_undoRelink_restoresOnlyTheRelinkedItemsBundlePath() {
        var relinked = makeItem(name: "old.wav", cues: [])
        relinked.media.bundlePath = "media/old.wav"
        let other = makeItem(name: "other.wav", cues: [])
        let doc = makeDocument(items: [relinked, other])
        let undo = UndoManager()
        let newMedia = MediaReference(displayName: "new.wav", kind: .audio, duration: 90, bookmarkData: Data([0x01]))
        CueCommands.relinkMedia(itemID: relinked.id, to: newMedia, in: doc, undoManager: undo)
        CueCommands.recordBundlePaths([relinked.id: "media/new.wav", other.id: "media/other.wav"], in: doc)

        undo.undo()
        XCTAssertEqual(doc.model.items.map(\.media.bundlePath), ["media/old.wav", "media/other.wav"])

        undo.redo()
        XCTAssertEqual(doc.model.items.map(\.media.bundlePath), ["media/new.wav", "media/other.wav"])
    }
}
