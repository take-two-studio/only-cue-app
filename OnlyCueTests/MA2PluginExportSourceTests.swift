import XCTest
@testable import OnlyCue

/// #960: unnumbered cues get their numbers when the plugin is exported.
@MainActor
final class MA2PluginExportSourceTests: XCTestCase {

    private let undo = UndoManager()
    private var document: CueListDocument!

    override func setUp() async throws {
        undo.groupsByEvent = false
        document = CueListDocument()
    }

    private func source(_ numbers: [Double?], isReadOnly: Bool = false) -> MA2PluginExportSource {
        let cues = numbers.enumerated().map { index, number in
            Cue(
                id: UUID(), typeID: UUID(), cueNumber: number, name: "c\(index)", time: Double(index), notes: "", fadeTime: .zero
            )
        }
        let media = MediaReference(displayName: "Song.wav", kind: .audio, duration: 10, bookmarkData: Data())
        let item = MediaItem(id: UUID(), media: media, cues: cues)
        document.model.items = [item]
        return MA2PluginExportSource(item: item, document: document, undoManager: undo, isReadOnly: isReadOnly)
    }

    private var numbers: [Double?] { document.model.items[0].cues.map(\.cueNumber) }

    func test_missingNumbersAreFilledInOnACopy() {
        let source = source([1, nil, 3, nil])

        XCTAssertEqual(source.cuesToNumber, 2)
        XCTAssertEqual(source.itemToExport().cues.map(\.cueNumber), [1, 2, 3, 4])
        XCTAssertEqual(numbers, [1, nil, 3, nil], "nothing is written before the export")
    }

    func test_savingWritesTheExportedNumbers_asOneUndoStep() {
        let source = source([1, nil, 3, nil])
        source.saveNumbers()

        XCTAssertEqual(numbers, [1, 2, 3, 4])
        XCTAssertEqual(source.cuesToNumber, 0)
        undo.undo()
        XCTAssertEqual(numbers, [1, nil, 3, nil])
        XCTAssertFalse(undo.canUndo)
    }

    func test_aCueAddedWhileTheSheetIsOpen_isExportedAndNumberedToo() {
        let source = source([1, nil])
        document.model.items[0].cues.append(
            Cue(id: UUID(), typeID: UUID(), cueNumber: nil, name: "late", time: 9, notes: "", fadeTime: .zero)
        )

        let exported = source.itemToExport().cues.map(\.cueNumber)
        source.saveNumbers()

        XCTAssertEqual(exported, [1, 2, 3])
        XCTAssertEqual(numbers, exported)
    }

    func test_inShowMode_cuesStayAsTheyAre_andTheExportIsBlocked() {
        let source = source([1, nil], isReadOnly: true)

        XCTAssertEqual(source.cuesToNumber, 0)
        source.saveNumbers()
        XCTAssertEqual(numbers, [1, nil])
        guard case .blocked(let issues) = outcome(source) else { return XCTFail("should be blocked") }
        XCTAssertEqual(issues, [.unnumbered(cues: [document.model.items[0].cues[1]])])
    }

    func test_usedTwice_stillBlocksTheExport() {
        guard case .blocked = outcome(source([1, 1, nil])) else { return XCTFail("should be blocked") }
    }

    func test_afterTheLargestNumber_theCueStaysUnnumbered_andTheExportIsBlocked() {
        XCTAssertEqual(source([9999, nil]).itemToExport().cues.last?.cueNumber, 9999.1)
        guard case .blocked = outcome(source([9999.999, nil])) else { return XCTFail("should be blocked") }
    }

    func test_aSongThatIsGone_hasNothingToExport() {
        let source = source([1])
        document.model.items = []
        guard case .blocked(let issues) = outcome(source) else { return XCTFail("should be blocked") }
        XCTAssertEqual(issues, [.noCues])
    }

    private func outcome(_ source: MA2PluginExportSource) -> MA2PushRequestBuilder.PluginOutcome {
        let target = MA2PushTarget(
            sequenceSlot: 1, timecodeSlot: 1, executorPage: 1, executorNumber: 1, timecodeCommand: .goto, includedTypeIDs: []
        )
        return MA2PushRequestBuilder.pluginOutcome(item: source.itemToExport(), target: target, framerate: .fps30, datetime: "")
    }
}
