import AVFoundation
import XCTest
@testable import OnlyCue

@MainActor
final class PlayerEngineTests: XCTestCase {

    func test_play_setsRateToOne() {
        let engine = PlayerEngine()
        engine.play()
        XCTAssertEqual(engine.rate, 1.0, accuracy: 0.001)
    }

    func test_play_reAnchorsObservedAt_forSmoothResume() async throws {
        // #537: on resume, play() must re-anchor currentTimeObservedAt to "now".
        // Otherwise PlayheadInterpolator extrapolates currentTime forward by the
        // whole paused gap (rate * (now - staleObservedAt)) until the next
        // observer tick, producing a visible jump-then-snap-back.
        let engine = PlayerEngine()
        // Let the anchor (set at construction) age, simulating a paused gap.
        try await Task.sleep(for: .milliseconds(60))
        let resumeInstant = CACurrentMediaTime()
        engine.play()
        XCTAssertGreaterThanOrEqual(
            engine.currentTimeObservedAt,
            resumeInstant - 0.005,
            "play() must re-anchor the time observation to ~now, not leave it stale"
        )
    }

    /// What has to hold from the first sound on cannot wait for `isPlaying` (#970).
    func test_willPlay_isCalledBeforeThePlayerStarts() async throws {
        let engine = PlayerEngine()
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        defer { try? FileManager.default.removeItem(at: url) }
        await engine.load(asset: AVURLAsset(url: url))
        var rates: [Float] = []
        engine.willPlay = { rates.append(engine.player.rate) }

        engine.play()
        engine.play()
        XCTAssertEqual(rates, [0], "once, and not again while it plays")

        engine.pause()
        engine.play()
        XCTAssertEqual(rates, [0, 0])
        engine.pause()
    }

    func test_loadingWhilePlaying_goesOnWithTheNewSong_andCallsWillPlayForIt() async throws {
        let engine = PlayerEngine()
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        defer { try? FileManager.default.removeItem(at: url) }
        let asset = AVURLAsset(url: url)
        await engine.load(asset: asset)
        engine.play()
        var heard: [(loaded: AVPlayerItem?, inPlayer: AVPlayerItem?)] = []
        engine.willPlay = { heard.append((engine.loadedItem, engine.player.currentItem)) }

        await engine.load(asset: asset)

        XCTAssertEqual(heard.count, 1)
        XCTAssertTrue(heard.first?.loaded === engine.loadedItem)
        XCTAssertFalse(heard.first?.inPlayer === engine.loadedItem, "before the player has it")
        XCTAssertGreaterThan(engine.player.rate, 0)
        engine.pause()
    }

    /// LTC and the cues would follow a playhead that jumps back to the old song.
    func test_loadingWhilePlaying_neverShowsTheOldSongsPosition() async throws {
        let engine = PlayerEngine()
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        defer { try? FileManager.default.removeItem(at: url) }
        await engine.load(asset: AVURLAsset(url: url))
        await engine.seek(to: 3)
        engine.play()
        for _ in 0..<100 where engine.currentTime < 3.2 { try await Task.sleep(for: .milliseconds(20)) }
        XCTAssertGreaterThan(engine.currentTime, 3.1)
        // As when the LTC device takes its time to open.
        engine.willPlay = { Thread.sleep(forTimeInterval: 0.15) }
        var highest: TimeInterval = 0
        func watch() {
            withObservationTracking { _ = engine.currentTime } onChange: {
                Task { @MainActor in
                    highest = max(highest, engine.currentTime)
                    watch()
                }
            }
        }

        let load = Task { await engine.load(asset: AVURLAsset(url: url)) }
        await Task.yield()
        watch()
        await load.value
        try await Task.sleep(for: .milliseconds(300))

        XCTAssertLessThan(highest, 1)
        engine.pause()
    }

    func test_pause_resetsRateToZero() {
        let engine = PlayerEngine()
        engine.play()
        engine.pause()
        XCTAssertEqual(engine.rate, 0.0, accuracy: 0.001)
    }

    func test_seek_updatesCurrentTime() async throws {
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        defer { try? FileManager.default.removeItem(at: url) }

        let engine = PlayerEngine()
        await engine.load(asset: AVURLAsset(url: url))
        await engine.seek(to: 2.5)

        XCTAssertEqual(engine.currentTime, 2.5, accuracy: 0.05)
    }

    // MARK: - Output-latency compensation (#611)

    /// play() must refresh `outputLatency` from the injected provider so the
    /// rendered playhead can subtract the audio pipeline's in-flight delay.
    /// Queried at play-time (not init) because the user can switch output
    /// devices between sessions of playback.
    func test_play_refreshesOutputLatencyFromProvider() {
        let engine = PlayerEngine(outputLatencyProvider: { 0.123 })
        XCTAssertEqual(engine.outputLatency, 0, accuracy: 1e-9, "no latency before first play")
        engine.play()
        XCTAssertEqual(engine.outputLatency, 0.123, accuracy: 1e-9)
    }

    func test_defaultProvider_yieldsSaneLatency() {
        // Default wiring goes to AudioOutputLatency.currentSeconds(), which
        // clamps to [0, 0.5] — the engine must inherit that sanity range.
        let engine = PlayerEngine()
        engine.play()
        XCTAssertGreaterThanOrEqual(engine.outputLatency, 0)
        XCTAssertLessThanOrEqual(engine.outputLatency, 0.5)
    }

    func test_load_populatesDuration() async throws {
        let url = try SilentAudioFixture.makeWAV(duration: 3)
        defer { try? FileManager.default.removeItem(at: url) }

        let engine = PlayerEngine()
        await engine.load(asset: AVURLAsset(url: url))

        XCTAssertEqual(engine.duration, 3.0, accuracy: 0.1)
    }
}
