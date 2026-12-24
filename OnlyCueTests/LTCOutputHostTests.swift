import AVFoundation
import SwiftUI
import XCTest
@testable import OnlyCue

/// Which item carries the music-only filter, and when (#864). Playback is never
/// started, so nothing is heard and no output device is opened. Whether the tone
/// is really gone from the sound still needs a listening check.
@MainActor
final class LTCOutputHostTests: XCTestCase {

    private var urls: [URL] = []
    private var window: NSWindow?

    override func tearDown() async throws {
        window?.contentView = nil
        window?.orderOut(nil)
        window = nil
        urls.forEach { try? FileManager.default.removeItem(at: $0) }
        urls = []
    }

    /// A silent stereo clip: no timecode can be read from either channel.
    private func makeClip(_ selection: LTCChannelSelection) throws -> MediaItem {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".wav")
        let format = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 48_000))
        buffer.frameLength = 48_000
        try AVAudioFile(forWriting: url, settings: format.settings).write(from: buffer)
        urls.append(url)
        var item = MediaItem(
            id: UUID(),
            media: MediaReference(
                displayName: url.lastPathComponent, kind: .audio, duration: 1, bookmarkData: try Bookmarks.create(for: url)
            ),
            cues: []
        )
        item.ltcChannelSelection = selection
        return item
    }

    private func makeDocument(_ items: [MediaItem]) -> CueListDocument {
        let document = CueListDocument()
        document.model.items = items
        document.model.activeItemID = items.first?.id
        return document
    }

    private func host(_ document: CueListDocument, _ engine: PlayerEngine) {
        let hosting = NSHostingView(rootView: Color.clear.ltcOutput(engine: engine, document: document))
        hosting.frame = CGRect(x: 0, y: 0, width: 10, height: 10)
        let window = NSWindow(contentRect: hosting.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        window.orderFront(nil)
        self.window = window
    }

    private func waitUntil(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<150 where !condition() {
            try await Task.sleep(for: .milliseconds(20))
        }
        XCTAssertTrue(condition(), what)
    }

    /// Long enough for a wrong change to have happened.
    private func settle() async throws {
        try await Task.sleep(for: .milliseconds(400))
    }

    func test_openingAClip_filtersItBeforePlay() async throws {
        let document = makeDocument([try makeClip(.channel(1))])
        let engine = PlayerEngine()
        try await MediaImporter.loadActive(into: document, engine: engine)

        host(document, engine)

        try await waitUntil("filtered while paused") { engine.loadedItem?.audioMix != nil }
    }

    func test_switchingToAClipOnTheSameChannel_filtersItBeforePlay() async throws {
        let first = try makeClip(.channel(1))
        let second = try makeClip(.channel(1))
        let document = makeDocument([first, second])
        let engine = PlayerEngine()
        host(document, engine)
        try await MediaImporter.loadActive(into: document, engine: engine)
        try await waitUntil("first clip filtered") { engine.loadedItem?.audioMix != nil }
        try await settle()
        let outgoing = engine.loadedItem

        CueCommands.setActiveItem(id: second.id, in: document)
        try await MediaImporter.loadActive(into: document, engine: engine)

        XCTAssertFalse(engine.loadedItem === outgoing)
        try await waitUntil("second clip filtered") { engine.loadedItem?.audioMix != nil }
    }

    func test_switchingClips_keepsTheOutgoingFilterUntilTheNextOneLoads() async throws {
        let filtered = try makeClip(.channel(1))
        let unfiltered = try makeClip(.none)
        let document = makeDocument([filtered, unfiltered])
        let engine = PlayerEngine()
        host(document, engine)
        try await MediaImporter.loadActive(into: document, engine: engine)
        try await waitUntil("filtered") { engine.loadedItem?.audioMix != nil }

        // Selected, but its file has not loaded: the first clip is still audible.
        CueCommands.setActiveItem(id: unfiltered.id, in: document)
        try await settle()
        XCTAssertNotNil(engine.loadedItem?.audioMix)

        try await MediaImporter.loadActive(into: document, engine: engine)
        try await settle()
        XCTAssertNil(engine.loadedItem?.audioMix, "No LTC filters nothing")
    }

    func test_changingTheChannel_andUndo_reachTheLoadedClip() async throws {
        let clip = try makeClip(.auto)
        let document = makeDocument([clip])
        let engine = PlayerEngine()
        let undoManager = UndoManager()
        host(document, engine)
        try await MediaImporter.loadActive(into: document, engine: engine)
        try await settle()
        XCTAssertNil(engine.loadedItem?.audioMix)

        CueCommands.setLTCChannelSelection(
            .channel(0), forItemID: clip.id, document: document, undoManager: undoManager
        )
        try await waitUntil("filtered") { engine.loadedItem?.audioMix != nil }

        undoManager.undo()
        try await waitUntil("unfiltered again") { engine.loadedItem?.audioMix == nil }
    }

    /// A playing player starts on a new item at once, so a filter that arrives
    /// later lets the tone through at every switch.
    func test_aClipIsFilteredBeforeItReachesThePlayer() async throws {
        let first = try makeClip(.channel(1))
        let second = try makeClip(.channel(1))
        let document = makeDocument([first, second])
        let engine = PlayerEngine()
        host(document, engine)
        try await settle()
        var filteredOnArrival: [Bool] = []
        let observation = engine.player.observe(\.currentItem, options: [.new]) { player, _ in
            filteredOnArrival.append(player.currentItem?.audioMix != nil)
        }
        defer { observation.invalidate() }

        try await MediaImporter.loadActive(into: document, engine: engine)
        CueCommands.setActiveItem(id: second.id, in: document)
        try await MediaImporter.loadActive(into: document, engine: engine)

        XCTAssertEqual(filteredOnArrival, [true, true])
    }

    /// Clicking through clips quickly: a slow file must not land on top of the
    /// clip picked after it.
    func test_aClipSwitchedAwayFromWhileLoading_isNotLoaded() async throws {
        let first = try makeClip(.auto)
        let second = try makeClip(.auto)
        let document = makeDocument([first, second])
        let engine = PlayerEngine()

        let slow = Task { try await MediaImporter.loadActive(into: document, engine: engine) }
        await Task.yield()
        CueCommands.setActiveItem(id: second.id, in: document)
        try await slow.value

        XCTAssertNil(engine.loadedItem)
    }

    /// Two loads of one clip can overlap (selecting it, and stepping to it to play).
    /// Play must wait for the new clip instead of starting the outgoing one.
    func test_playWhileAClipIsBeingPrepared_startsThatClip() async throws {
        let clip = try makeClip(.auto)
        let url = try XCTUnwrap(urls.first)
        let engine = PlayerEngine()
        await engine.load(asset: AVURLAsset(url: url), for: UUID())
        let (gate, openGate) = AsyncStream<Void>.makeStream()
        engine.prepareItem = { _, _ in for await _ in gate {} }

        let load = Task { await engine.load(asset: AVURLAsset(url: url), for: clip.id) }
        try await Task.sleep(for: .milliseconds(50))
        engine.play()
        XCTAssertEqual(engine.player.rate, 0, "the outgoing clip must not start")
        openGate.finish()
        await load.value

        XCTAssertEqual(engine.loadedClipID, clip.id)
        XCTAssertGreaterThan(engine.player.rate, 0)
        engine.pause()
    }
}
