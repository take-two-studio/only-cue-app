import AVFoundation
import SwiftUI
import XCTest
@testable import OnlyCue

/// When the song's normal playback is silenced so that it never mixes onto the LTC
/// channel (#915). Nothing is heard: the device UIDs are made up, so LTC cannot start,
/// or its level is zero.
@MainActor
final class LTCOutputHostMuteTests: XCTestCase {

    private let suiteName = "com.chienchuanw.OnlyCue.LTCOutputHostMuteTests"
    private var window: NSWindow?
    private var clipURL: URL?
    private var defaultUID: String? = "main"
    private var store: LTCRoutingStore!
    private var defaultOutput: DefaultAudioOutput!

    override func setUp() async throws {
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suiteName))
        defaults.removePersistentDomain(forName: suiteName)
        store = LTCRoutingStore(defaults: defaults)
        defaultOutput = DefaultAudioOutput { [weak self] in self?.defaultUID }
    }

    override func tearDown() async throws {
        window?.contentView = nil
        window?.orderOut(nil)
        window = nil
        if let clipURL { try? FileManager.default.removeItem(at: clipURL) }
        UserDefaults(suiteName: suiteName)?.removePersistentDomain(forName: suiteName)
    }

    private func route(to uid: String?, roles: [ChannelRole] = [.ltc, .silent]) {
        store.update(LTCRoutingSettings(isEnabled: true, deviceUID: uid, channelRoles: roles))
    }

    private func host(_ document: CueListDocument = CueListDocument()) -> PlayerEngine {
        let engine = PlayerEngine()
        let hosting = NSHostingView(rootView: Color.clear.ltcOutput(
            engine: engine, document: document, routing: store, defaultOutput: defaultOutput
        ))
        hosting.frame = CGRect(x: 0, y: 0, width: 10, height: 10)
        let window = NSWindow(contentRect: hosting.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        window.orderFront(nil)
        self.window = window
        return engine
    }

    private func waitUntil(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<150 where !condition() {
            try await Task.sleep(for: .milliseconds(20))
        }
        XCTAssertTrue(condition(), what)
    }

    private func settle() async throws {
        try await Task.sleep(for: .milliseconds(300))
    }

    /// The player starts before the host hears of it, so play is too late.
    func test_sharingTheDefaultOutput_mutesTheSong_beforePlay() async throws {
        route(to: "main")
        let engine = host()
        try await waitUntil("muted") { engine.player.volume == 0 }
    }

    func test_systemDefault_mutesTheSong_beforePlay() async throws {
        route(to: nil)
        let engine = host()
        try await waitUntil("muted") { engine.player.volume == 0 }
    }

    func test_anotherDevice_keepsTheSongAudible() async throws {
        route(to: "interface")
        let engine = host()
        try await settle()
        XCTAssertEqual(engine.player.volume, 1)
    }

    func test_changingTheDefaultOutput_decidesAgain() async throws {
        route(to: "interface")
        let engine = host()
        try await settle()

        defaultUID = "interface"
        defaultOutput.refresh()
        try await waitUntil("muted on the same device") { engine.player.volume == 0 }

        defaultUID = "main"
        defaultOutput.refresh()
        try await waitUntil("heard again") { engine.player.volume == 1 }
    }

    func test_turningLTCOff_bringsTheSongBack() async throws {
        route(to: "main")
        let engine = host()
        try await waitUntil("muted") { engine.player.volume == 0 }

        store.update(store.settings.settingEnabled(false))
        try await waitUntil("heard again") { engine.player.volume == 1 }
    }

    /// No LTC can be disturbed then, and the show goes on with sound.
    func test_whenLTCCannotStart_theSongIsHeard() async throws {
        route(to: "main")
        let document = CueListDocument()
        let item = try makeSilentClip()
        document.model.items = [item]
        document.model.activeItemID = item.id
        let engine = host(document)
        try await MediaImporter.loadActive(into: document, engine: engine)
        try await waitUntil("muted") { engine.player.volume == 0 }

        engine.play()
        try await waitUntil("heard") { engine.player.volume == 1 }
        XCTAssertTrue(engine.isPlaying)
        engine.pause()
    }

    /// Play can come before the host has heard that LTC stopped. That late news must
    /// not take the music off the Track channels again.
    func test_playRightAfterPause_keepsTheMusicOnTheTrackChannels() async throws {
        guard AudioOutputDeviceList.defaultOutput() != nil else { throw XCTSkip("needs an audio output") }
        store.update(LTCRoutingSettings(
            isEnabled: true, deviceUID: nil, channelRoles: [.ltc, .trackLeft], amplitude: 0
        ))
        let document = CueListDocument()
        let item = try makeSilentClip()
        document.model.items = [item]
        document.model.activeItemID = item.id
        let engine = host(document)
        try await MediaImporter.loadActive(into: document, engine: engine)
        let loaded = try XCTUnwrap(engine.loadedItem)
        engine.play()
        try await waitUntil("music tapped") { loaded.audioMix != nil }

        var playedAgain = false
        let observation = loaded.observe(\.audioMix, options: [.new]) { item, _ in
            guard item.audioMix == nil, !playedAgain else { return }
            playedAgain = true
            MainActor.assumeIsolated { engine.play() }
        }
        defer { observation.invalidate() }
        engine.pause()
        try await waitUntil("played again") { playedAgain }
        try await settle()

        XCTAssertTrue(engine.isPlaying)
        XCTAssertNotNil(loaded.audioMix, "the music is still tapped")
        XCTAssertEqual(engine.player.volume, 0)
        engine.pause()
    }

    private func makeSilentClip() throws -> MediaItem {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".wav")
        clipURL = url
        let format = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 480_000))
        buffer.frameLength = 480_000
        try AVAudioFile(forWriting: url, settings: format.settings).write(from: buffer)
        return MediaItem(
            id: UUID(),
            media: MediaReference(
                displayName: url.lastPathComponent, kind: .audio, duration: 10, bookmarkData: try Bookmarks.create(for: url)
            ),
            cues: []
        )
    }
}
