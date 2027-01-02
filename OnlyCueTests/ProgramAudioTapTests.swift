import AVFoundation
import XCTest
@testable import OnlyCue

/// The tap on a playing item. The player is muted, so nothing is heard.
@MainActor
final class ProgramAudioTapTests: XCTestCase {

    /// The player can call a tap once more after its removal. That block would come in
    /// front of what the next tap brings, and the music would be late (#970).
    func test_afterDetach_nothingMoreIsPushed() async throws {
        try XCTSkipIf(AudioOutputDeviceList.defaultOutput() == nil, "needs an audio output")
        let url = try makeClip()
        defer { try? FileManager.default.removeItem(at: url) }
        let engine = PlayerEngine()
        engine.setAudioMuted(true)
        let asset = AVURLAsset(url: url)
        _ = try await asset.load(.tracks)
        await engine.load(asset: asset)
        let item = try XCTUnwrap(engine.loadedItem)
        let track = try XCTUnwrap(ProgramAudioTap.loadedTrack(of: item))
        let ring = ProgramAudioRingBuffer(capacityFrames: 48_000)
        engine.play()
        defer { engine.pause() }

        // The call comes every 85 ms: the removal has to fall just before one.
        for step in 0..<8 {
            let tap = ProgramAudioTap(ring: ring, renderSampleRate: 48_000)
            tap.attach(to: item, track: track)
            var delivered = false
            for _ in 0..<100 where !delivered {
                try await Task.sleep(for: .milliseconds(10))
                delivered = hasMusic(ring)
            }
            XCTAssertTrue(delivered, "the tap works")

            try await Task.sleep(for: .milliseconds(step * 12))
            _ = hasMusic(ring)
            tap.detach()
            let next = ProgramAudioTap(ring: ProgramAudioRingBuffer(capacityFrames: 48_000), renderSampleRate: 48_000)
            next.attach(to: item, track: track)
            try await Task.sleep(for: .milliseconds(150))
            XCTAssertFalse(hasMusic(ring))
            next.detach()
        }
    }

    private func hasMusic(_ ring: ProgramAudioRingBuffer) -> Bool {
        var found = false
        ring.drain(frameCount: 48_000) { _, left, _ in if left != 0 { found = true } }
        return found
    }

    /// 20 s with no silent sample.
    private func makeClip() throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".wav")
        let format = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 960_000))
        buffer.frameLength = 960_000
        let channels = try XCTUnwrap(buffer.floatChannelData)
        for channel in 0..<2 { channels[channel].update(repeating: 0.1, count: 960_000) }
        try AVAudioFile(forWriting: url, settings: format.settings).write(from: buffer)
        return url
    }
}
