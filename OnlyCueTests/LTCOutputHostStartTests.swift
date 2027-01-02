import AVFoundation
import SwiftUI
import XCTest
@testable import OnlyCue

/// LTC and the music on the Track channels start together (#970), and LTC goes on at
/// the song's position after its device has changed (#983). Nothing is heard: the clips
/// are silent and the level of LTC is zero. Whether both really leave the device together
/// is measured on the running engine, not here.
@MainActor
final class LTCOutputHostStartTests: XCTestCase {

    private let suiteName = "com.chienchuanw.OnlyCue.LTCOutputHostStartTests"
    private var window: NSWindow?
    private var clipURL: URL?
    private var store: LTCRoutingStore!
    private var output: LTCAudioOutput!
    private var devices: [String] = []
    private var document: CueListDocument!
    private var defaultOutput: DefaultAudioOutput!

    override func setUp() async throws {
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suiteName))
        defaults.removePersistentDomain(forName: suiteName)
        store = LTCRoutingStore(defaults: defaults)
        defaultOutput = DefaultAudioOutput(
            read: { AudioOutputDeviceList.defaultOutput()?.uid }, readDevices: { [weak self] in self?.devices ?? [] }
        )
    }

    override func tearDown() async throws {
        window?.contentView = nil
        window?.orderOut(nil)
        window = nil
        if let clipURL { try? FileManager.default.removeItem(at: clipURL) }
        UserDefaults(suiteName: suiteName)?.removePersistentDomain(forName: suiteName)
    }

    private struct OutputReader: View {
        @Environment(\.ltcOutput) private var output
        let found: (LTCAudioOutput) -> Void
        var body: some View {
            Color.clear.onAppear { if let output { found(output) } }
        }
    }

    /// A window with the clip loaded, paused at its start.
    private func open(
        _ url: URL, deviceUID: String? = nil, roles: [ChannelRole] = [.ltc, .trackLeft]
    ) async throws -> PlayerEngine {
        try XCTSkipIf(AudioOutputDeviceList.defaultOutput() == nil, "needs an audio output")
        clipURL = url
        store.update(LTCRoutingSettings(
            isEnabled: true, deviceUID: deviceUID, channelRoles: roles, amplitude: 0
        ))
        var item = MediaItem(
            id: UUID(),
            media: MediaReference(
                displayName: url.lastPathComponent, kind: .audio, duration: 10, bookmarkData: try Bookmarks.create(for: url)
            ),
            cues: []
        )
        item.ltcChannelSelection = .none
        document = CueListDocument()
        document.model.items = [item]
        document.model.activeItemID = item.id
        let engine = PlayerEngine()
        let hosting = NSHostingView(rootView: OutputReader { self.output = $0 }.ltcOutput(
            engine: engine, document: document, routing: store, defaultOutput: defaultOutput
        ))
        hosting.frame = CGRect(x: 0, y: 0, width: 10, height: 10)
        let window = NSWindow(contentRect: hosting.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        window.orderFront(nil)
        self.window = window
        try await waitUntil("host appeared") { self.output != nil && engine.prepareItem != nil }
        try await MediaImporter.loadActive(into: document, engine: engine)
        return engine
    }

    private func waitUntil(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<150 where !condition() {
            try await Task.sleep(for: .milliseconds(20))
        }
        XCTAssertTrue(condition(), what)
    }

    /// The player starts at once, so a tap that comes later misses the first sound.
    func test_play_tapsTheMusicFirst_andLTCWaitsForIt() async throws {
        let engine = try await open(try makeSilentClip())
        XCTAssertNil(engine.loadedItem?.audioMix, "nothing is tapped while paused")

        engine.play()

        XCTAssertNotNil(engine.loadedItem?.audioMix, "tapped as soon as it plays")
        XCTAssertTrue(output.isWaitingForMusic)
        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        XCTAssertEqual(output.startTimecode?.frameCount, 0)
        XCTAssertEqual(engine.player.volume, 0)
        engine.pause()
    }

    func test_goingOnAfterAPause_startsLTCAtThePositionOfTheMusic() async throws {
        let engine = try await open(try makeSilentClip())
        await engine.seek(to: 4)

        engine.play()

        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        XCTAssertEqual(output.startTimecode?.totalSeconds ?? 0, 4, accuracy: 0.04)
        engine.pause()
    }

    func test_pausingWhileLTCWaits_leavesItOff() async throws {
        let engine = try await open(try makeSilentClip())
        engine.play()
        engine.pause()

        try await Task.sleep(for: .milliseconds(1_300))

        XCTAssertFalse(output.isRunning)
        XCTAssertFalse(output.isWaitingForMusic)
    }

    /// Too quick for the window to hear that the song played at all.
    func test_playAndPauseAtOnce_leavesLTCOff() async throws {
        for url in [try makeSilentClip(), try await makeVideoWithoutSound()] {
            let engine = try await open(url)
            try await Task.sleep(for: .milliseconds(300))
            engine.play()
            engine.pause()
            try await waitUntil("LTC stopped") { !self.output.isRunning }
            try await Task.sleep(for: .milliseconds(300))
            XCTAssertFalse(output.isRunning)
            try? FileManager.default.removeItem(at: url)
            output = nil
        }
    }

    /// Each restart would silence LTC and the music while the slider moves.
    func test_changingTheLevel_doesNotRestartLTC() async throws {
        let engine = try await open(try makeSilentClip())
        engine.play()
        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        var restarted = false
        let observation = output.$isWaitingForMusic.dropFirst().sink { if $0 { restarted = true } }
        defer { observation.cancel() }

        store.update(store.settings.settingAmplitude(0.0001))
        try await Task.sleep(for: .milliseconds(200))

        XCTAssertFalse(restarted)
        XCTAssertTrue(output.isRunning)
        XCTAssertEqual(output.amplitude, 0.0001)
        engine.pause()
    }

    func test_changingTheLevelAndTheFramerateTogether_usesTheNewFramerate() async throws {
        let engine = try await open(try makeSilentClip())
        engine.play()
        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }

        store.update(store.settings.settingAmplitude(0.0001))
        document.model.timecodeSettings = ProjectTimecodeSettings(framerate: .fps25)

        try await waitUntil("new framerate") { self.output.startTimecode?.rate == .fps25 }
        engine.pause()
    }

    /// A song is made active before its file is loaded; until then the other one plays.
    func test_whileAnotherSongIsChosen_LTCStaysWithTheOneThatPlays() async throws {
        let engine = try await open(try makeSilentClip())
        engine.play()
        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        var next = try XCTUnwrap(document.model.items.first)
        next = MediaItem(id: UUID(), media: next.media, cues: [])
        next.startTimecodeFrames = 2 * 60 * 60 * 30
        document.model.items.append(next)
        document.model.activeItemID = next.id

        output.handleConfigurationChange()

        try await waitUntil("LTC goes on") { self.output.isRunning && !self.output.isWaitingForMusic }
        XCTAssertLessThan(output.startTimecode?.totalSeconds ?? .infinity, 10)
        engine.pause()
    }

    /// For MIDI timecode, which has to agree with LTC.
    func test_otherTimecodeIsToldWhenLTCStarts() async throws {
        let engine = try await open(try makeSilentClip())
        XCTAssertEqual(engine.timecodeStart, .withPlayback)

        engine.play()
        XCTAssertEqual(engine.timecodeStart, .waiting)

        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        guard case .at(let position, _) = engine.timecodeStart else { return XCTFail("no start") }
        XCTAssertEqual(position, 0, accuracy: 0.001)

        engine.pause()
        try await waitUntil("back to normal") { engine.timecodeStart == .withPlayback }
    }

    /// There is no first sound to wait for, so LTC goes by the player's clock.
    func test_aFileWithoutSound_startsLTCWithThePlayer() async throws {
        let engine = try await open(try await makeVideoWithoutSound())
        engine.play()
        try await assertInStep(engine)
        engine.pause()
    }

    // MARK: - In step with the song (#985)

    /// What goes out right now, compared with the player's clock. With Track channels the
    /// music itself is later than that clock, and LTC goes with the music.
    private func assertInStep(
        _ engine: PlayerEngine, within tolerance: TimeInterval = 0.03, line: UInt = #line
    ) async throws {
        try await waitUntil("LTC runs") { self.output.isRunning && !self.output.isWaitingForMusic }
        try await Task.sleep(for: .milliseconds(500))
        guard case .at(let position, let hostTime) = engine.timecodeStart else { return XCTFail("no start", line: line) }
        let clock = try XCTUnwrap(engine.clock, "the song should play", line: line)
        XCTAssertEqual(position + clock.hostTime - hostTime, clock.position, accuracy: tolerance, line: line)
        XCTAssertEqual(output.startTimecode?.totalSeconds ?? -1, position, accuracy: 0.001, line: line)
    }

    func test_withoutTrackChannels_LTCFollowsThePlayer() async throws {
        let engine = try await open(try makeSilentClip(), roles: [.ltc])

        engine.play()
        XCTAssertNil(engine.loadedItem?.audioMix, "nothing is tapped")
        try await assertInStep(engine)

        engine.pause()
        try await waitUntil("LTC stopped") { !self.output.isRunning }
        engine.play()
        try await assertInStep(engine)
        engine.pause()
    }

    func test_afterAJumpDuringPlayback_LTCIsInStepAgain() async throws {
        // The device plays the music of the Track channels a little after the player's clock.
        for (roles, tolerance) in [([ChannelRole.ltc], 0.03), ([.ltc, .trackLeft], 0.12)] {
            let url = try makeSilentClip()
            defer { try? FileManager.default.removeItem(at: url) }
            let engine = try await open(url, roles: roles)
            engine.play()
            try await assertInStep(engine, within: tolerance)
            for target in [5, 4.7, 1.0] {
                await engine.seek(to: target)
                try await assertInStep(engine, within: tolerance)
            }
            engine.pause()
            try await waitUntil("LTC stopped") { !self.output.isRunning }
            output = nil
        }
    }

    func test_whenTheDeviceChanges_LTCGoesOnAtTheSongsPosition() async throws {
        let engine = try await open(try makeSilentClip())
        engine.play()
        try await waitUntil("LTC started") { self.output.isRunning && !self.output.isWaitingForMusic }
        try await waitUntil("played for a second") { engine.currentTime > 1 }

        output.handleConfigurationChange()

        XCTAssertTrue(output.isWaitingForMusic)
        try await waitUntil("LTC goes on") { self.output.isRunning && !self.output.isWaitingForMusic }
        XCTAssertEqual(output.startTimecode?.totalSeconds ?? 0, engine.currentTime, accuracy: 0.5)
        engine.pause()
    }

    func test_whenItsDeviceComesBack_LTCStartsAgain() async throws {
        let engine = try await open(try makeSilentClip(), deviceUID: "unplugged")
        engine.play()
        try await waitUntil("LTC failed") { self.output.lastError != nil }
        try await Task.sleep(for: .milliseconds(200))
        var tries = 0
        let observation = output.$lastError.dropFirst().sink { if $0 != nil { tries += 1 } }
        defer { observation.cancel() }

        devices = ["headphones"]
        defaultOutput.refresh()
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertEqual(tries, 0, "another device is none of its business")

        devices = ["headphones", "unplugged"]
        defaultOutput.refresh()

        try await waitUntil("tried again") { tries > 0 }
        engine.pause()
    }

}

// MARK: - Clips

private extension LTCOutputHostStartTests {

    func temporaryURL(_ ending: String) -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ending)
    }

    func makeSilentClip() throws -> URL {
        let url = temporaryURL(".wav")
        let format = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 480_000))
        buffer.frameLength = 480_000
        try AVAudioFile(forWriting: url, settings: format.settings).write(from: buffer)
        return url
    }

    func makeVideoWithoutSound() async throws -> URL {
        let url = temporaryURL(".mov")
        let writer = try AVAssetWriter(outputURL: url, fileType: .mov)
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: 64, AVVideoHeightKey: 64
        ])
        let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: nil)
        writer.add(input)
        XCTAssertTrue(writer.startWriting())
        writer.startSession(atSourceTime: .zero)
        var pixels: CVPixelBuffer?
        CVPixelBufferCreate(nil, 64, 64, kCVPixelFormatType_32BGRA, nil, &pixels)
        let frame = try XCTUnwrap(pixels)
        for second in 0..<5 {
            while !input.isReadyForMoreMediaData { try await Task.sleep(for: .milliseconds(5)) }
            adaptor.append(frame, withPresentationTime: CMTime(value: CMTimeValue(second), timescale: 1))
        }
        input.markAsFinished()
        await writer.finishWriting()
        return url
    }
}
