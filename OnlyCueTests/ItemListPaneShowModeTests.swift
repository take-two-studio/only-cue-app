import AppKit
import SwiftUI
import XCTest
@testable import OnlyCue

/// #941 — between two songs of a show nothing plays, but a stray click on the
/// media list must not switch songs any more than it does during one (#912).
@MainActor
final class ItemListPaneShowModeTests: XCTestCase {

    private let engine = PlayerEngine()

    func test_showMode_whileTheNextSongLoads_aClickKeepsIt() async throws {
        let document = Self.document()
        let table = try await mountList(of: document, mode: .show)
        let load = Gate()
        let change = engine.startSong { await load.wait() }

        click(row: 2, in: table)
        try await Task.sleep(for: .milliseconds(200))

        XCTAssertEqual(document.model.activeItemID, document.model.items[0].id)
        load.open()
        await change.value
    }

    /// Also shows that the click above reaches the list.
    func test_showMode_onceTheNextSongFailedToLoad_aClickSwitches() async throws {
        let document = Self.document()
        let table = try await mountList(of: document, mode: .show)
        await engine.startSong {}.value

        click(row: 2, in: table)

        try await waitUntil { document.model.activeItemID == document.model.items[2].id }
    }

    func test_cueMode_whileTheNextSongLoads_aClickSwitches() async throws {
        let document = Self.document()
        let table = try await mountList(of: document, mode: .cue)
        let load = Gate()
        let change = engine.startSong { await load.wait() }

        click(row: 2, in: table)

        try await waitUntil { document.model.activeItemID == document.model.items[2].id }
        load.open()
        await change.value
    }

    // MARK: - Helpers

    private static func document() -> CueListDocument {
        let document = CueListDocument()
        CueCommands.addItems(["a", "b", "c"].map(makeItem(name:)), to: document, undoManager: nil)
        CueCommands.setActiveItem(id: document.model.items[0].id, in: document)
        return document
    }

    private static func makeItem(name: String) -> MediaItem {
        let media = MediaReference(displayName: name, kind: .audio, duration: 30, bookmarkData: Data([0x00]))
        return MediaItem(id: UUID(), media: media, cues: [])
    }

    private func mountList(of document: CueListDocument, mode: EditorMode) async throws -> NSTableView {
        let hosting = NSHostingView(rootView: ItemListPane(
            document: document,
            engine: engine,
            editorMode: mode,
            onDropURLs: { _ in false }
        ))
        hosting.frame = CGRect(x: 0, y: 0, width: 260, height: 400)
        let window = NSWindow(contentRect: hosting.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        window.orderFront(nil)
        addTeardownBlock { @MainActor in window.close() }

        var table: NSTableView?
        try await waitUntil {
            hosting.layoutSubtreeIfNeeded()
            table = Self.findTableView(in: hosting)
            return table?.numberOfRows == 3
        }
        return try XCTUnwrap(table)
    }

    private static func findTableView(in view: NSView) -> NSTableView? {
        (view as? NSTableView) ?? view.subviews.lazy.compactMap(findTableView(in:)).first
    }

    /// Selects the row the way a click does.
    private func click(row: Int, in table: NSTableView) {
        table.selectRowIndexes([row], byExtendingSelection: false)
    }

    private func waitUntil(_ condition: () -> Bool, line: UInt = #line) async throws {
        for _ in 0..<100 where !condition() { try await Task.sleep(for: .milliseconds(20)) }
        XCTAssertTrue(condition(), line: line)
    }
}

/// Holds `wait()` until `open()`, like a file on a slow disk.
@MainActor
final class Gate {
    private var isOpen = false
    private var waiting: [CheckedContinuation<Void, Never>] = []

    func wait() async {
        if !isOpen { await withCheckedContinuation { waiting.append($0) } }
    }

    func open() {
        isOpen = true
        waiting.forEach { $0.resume() }
        waiting = []
    }
}
