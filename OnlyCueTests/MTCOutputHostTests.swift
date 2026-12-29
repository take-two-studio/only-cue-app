import CoreMIDI
import SwiftUI
import XCTest
@testable import OnlyCue

/// What a console receives when songs are opened and chosen while nothing plays,
/// read from a virtual MIDI destination (#965).
@MainActor
final class MTCOutputHostTests: XCTestCase {

    private var client = MIDIClientRef()
    private var destination = MIDIEndpointRef()
    private let received = ReceivedLocates()
    private var windows: [NSWindow] = []
    private var urls: [URL] = []

    override func setUp() async throws {
        MIDIClientCreateWithBlock("MTCOutputHostTests" as CFString, &client, nil)
        MIDIDestinationCreateWithProtocol(client, "OnlyCue Tests" as CFString, ._1_0, &destination) { [received] list, _ in
            received.add(list)
        }
        var uid: Int32 = 0
        MIDIObjectGetIntegerProperty(destination, kMIDIPropertyUniqueID, &uid)
        // In memory only, so the settings of whoever runs this stay as they are.
        MTCOutputStore.shared.applyEphemeralForUITests(MTCOutputSettings(isEnabled: true, destinationUID: String(uid)))
    }

    override func tearDown() async throws {
        MTCOutputStore.shared.applyEphemeralForUITests(.default)
        for window in windows {
            window.contentView = nil // or it would still answer to the next test
            window.close()
        }
        MIDIEndpointDispose(destination)
        MIDIClientDispose(client)
        urls.forEach { try? FileManager.default.removeItem(at: $0) }
    }

    /// Another window may be running a show on the same console.
    func test_openingADocument_sendsNothing() async throws {
        let (_, engine) = try open(songsStartingAt: [5])

        try await waitUntil("the song loads") { engine.loadedItem != nil }
        try await settle()

        XCTAssertEqual(received.all, [])
    }

    /// The position of the last song must not be added to the start of the next one.
    func test_choosingAnotherSongWhileStopped_locatesToItsStart() async throws {
        let (document, engine) = try open(songsStartingAt: [1, 2])
        try await waitUntil("the song loads") { engine.loadedItem != nil }
        await engine.seek(to: 1)
        try await settle()
        XCTAssertEqual(received.all, ["01:00:01:00"])

        CueCommands.setActiveItem(id: document.model.items[1].id, in: document)
        try await waitUntil("the next song loads") { engine.loadedClipID == document.model.items[1].id }
        try await settle()

        XCTAssertEqual(received.all, ["01:00:01:00", "02:00:00:00"])
    }

    /// The first song to load is not the one the document opened with.
    func test_choosingASongAfterAMissingOne_locatesToItsStart() async throws {
        let (document, engine) = try open(songsStartingAt: [1, 2], firstIsMissing: true)
        try await settle()
        XCTAssertNil(engine.loadedItem)

        CueCommands.setActiveItem(id: document.model.items[1].id, in: document)
        try await waitUntil("the next song loads") { engine.loadedClipID == document.model.items[1].id }
        try await settle()

        XCTAssertEqual(received.all, ["02:00:00:00"])
    }

    // MARK: - Helpers

    /// Opens a document with silent songs that start at the given hours.
    private func open(
        songsStartingAt hours: [Int],
        firstIsMissing: Bool = false
    ) throws -> (CueListDocument, PlayerEngine) {
        let document = CueListDocument()
        document.model.items = try hours.map { hour in
            let url = try SilentAudioFixture.makeWAV(duration: 2)
            urls.append(url)
            let bookmark = try Bookmarks.create(for: url)
            let media = MediaReference(displayName: "\(hour)", kind: .audio, duration: 2, bookmarkData: bookmark)
            var item = MediaItem(id: UUID(), media: media, cues: [])
            item.startTimecodeFrames = hour * 3600 * 30
            return item
        }
        if firstIsMissing { try FileManager.default.removeItem(at: urls[0]) }
        document.model.activeItemID = document.model.items.first?.id
        let engine = PlayerEngine()
        let hosting = NSHostingView(rootView: LoadsActiveSong(document: document, engine: engine))
        hosting.frame = CGRect(x: 0, y: 0, width: 10, height: 10)
        let window = NSWindow(contentRect: hosting.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        window.orderFront(nil)
        windows.append(window)
        return (document, engine)
    }

    private func waitUntil(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<150 where !condition() { try await Task.sleep(for: .milliseconds(20)) }
        XCTAssertTrue(condition(), what)
    }

    /// Longer than the locate throttle, and long enough for a wrong message to arrive.
    private func settle() async throws {
        try await Task.sleep(for: .milliseconds(400))
    }
}

/// Loads the active song as `DocumentView` does.
private struct LoadsActiveSong: View {
    @ObservedObject var document: CueListDocument
    let engine: PlayerEngine

    var body: some View {
        Color.clear
            .task(id: document.model.activeItemID) { try? await MediaImporter.loadActive(into: document, engine: engine) }
            .mtcOutput(engine: engine, document: document)
    }
}

/// The Full Frame messages (`F0 7F 7F 01 01 hh mm ss ff F7`) that arrived, as timecode.
private final class ReceivedLocates: @unchecked Sendable {
    private let lock = NSLock()
    private var timecodes: [String] = []

    var all: [String] { lock.withLock { timecodes } }

    func add(_ list: UnsafePointer<MIDIEventList>) {
        var bytes: [UInt8] = []
        for packet in list.unsafeSequence() {
            let words = Array(packet.words())
            // System exclusive data comes as two words: type 3, a byte count, six bytes.
            for index in words.indices.dropLast() where words[index] >> 28 == 3 {
                let (first, second) = (words[index], words[index + 1])
                let data = [first >> 8, first, second >> 24, second >> 16, second >> 8, second].map { UInt8($0 & 0xFF) }
                bytes += data.prefix(Int((first >> 16) & 0xF))
            }
        }
        guard bytes.count >= 8, bytes[2] == 1, bytes[3] == 1 else { return }
        let timecode = String(format: "%02d:%02d:%02d:%02d", bytes[4] & 0x1F, bytes[5], bytes[6], bytes[7])
        lock.withLock { timecodes.append(timecode) }
    }
}
