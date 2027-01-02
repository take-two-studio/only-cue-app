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
    private func open(_ url: URL, deviceUID: String? = nil) async throws -> PlayerEngine {
        try XCTSkipIf(AudioOutputDeviceList.defaultOutput() == nil, "needs an audio output")
        clipURL = url
        store.update(LTCRoutingSettings(
            isEnabled: true, deviceUID: deviceUID, channelRoles: [.ltc, .trackLeft], amplitude: 0
        ))
        let item = MediaItem(
            id: UUID(),
            media: MediaReference(
                displayName: url.lastPathComponent, kind: .audio, duration: 10, bookmarkData: try Bookmarks.create(for: url)
            ),
            cues: []
        )
        let document = CueListDocument()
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

    func test_aFileWithoutSound_startsLTCAtOnce() async throws {
        let engine = try await open(try await makeVideoWithoutSound())
        engine.play()
        try await waitUntil("LTC runs") { self.output.isRunning }
        XCTAssertFalse(output.isWaitingForMusic)
        engine.pause()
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

        devices = ["unplugged"]
        defaultOutput.refresh()

        try await waitUntil("tried again") { tries > 0 }
        engine.pause()
    }

    // MARK: - Clips

    private func temporaryURL(_ ending: String) -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ending)
    }

    private func makeSilentClip() throws -> URL {
        let url = temporaryURL(".wav")
        let format = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 480_000))
        buffer.frameLength = 480_000
        try AVAudioFile(forWriting: url, settings: format.settings).write(from: buffer)
        return url
    }

    private func makeVideoWithoutSound() async throws -> URL {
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
