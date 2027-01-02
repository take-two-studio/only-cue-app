import AVFoundation
import XCTest
@testable import OnlyCue

/// Stop wins over a seek or a load that plays when it is done (#919).
@MainActor
final class StopWinsTests: XCTestCase {

    private func makeEngine() async throws -> (PlayerEngine, MediaItem) {
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        let engine = PlayerEngine()
        let cue = Cue(id: UUID(), typeID: UUID(), cueNumber: 1, name: "", time: 2, notes: "", fadeTime: .zero)
        let media = MediaReference(displayName: "a", kind: .audio, duration: 5, bookmarkData: try Bookmarks.create(for: url))
        let item = MediaItem(id: UUID(), media: media, cues: [cue])
        await engine.load(asset: AVURLAsset(url: url), for: item.id)
        return (engine, item)
    }

    private func go(_ engine: PlayerEngine, _ item: MediaItem) -> SeekTaskBox {
        let document = CueListDocument()
        document.model.items = [item]
        document.model.activeItemID = item.id
        let box = SeekTaskBox()
        MiniPlaybackActions(
            engine: engine, document: document, context: MiniPlayerContext(), timecodeOutputEnabled: false, seekTaskBox: box
        ).go()
        return box
    }

    func test_go_plays() async throws {
        let (engine, item) = try await makeEngine()
        await go(engine, item).task?.value
        XCTAssertTrue(engine.isPlaying)
        XCTAssertEqual(engine.currentTime, 2, accuracy: 0.2)
        engine.pause()
    }

    func test_stopRightAfterGo_staysStopped() async throws {
        let (engine, item) = try await makeEngine()
        let box = go(engine, item)
        engine.pause()
        await box.task?.value
        XCTAssertFalse(engine.isPlaying)
        XCTAssertEqual(engine.player.rate, 0)
    }

    /// Play after Pause is what counts.
    func test_playAfterAPause_letsTheWaitingStartGoAhead() async throws {
        let (engine, _) = try await makeEngine()
        let pauses = engine.pauses
        engine.pause()
        engine.play(unlessPausedSince: pauses)
        XCTAssertEqual(engine.player.rate, 0)

        engine.play()
        engine.pauseWithoutRequest()
        engine.play(unlessPausedSince: pauses)
        XCTAssertGreaterThan(engine.player.rate, 0)
        engine.pause()
    }

    /// Pause at Each Cue, and the pause while the waveform is dragged.
    func test_aPauseNobodyAskedFor_doesNotKeepTheNextSongSilent() async throws {
        let (engine, _) = try await makeEngine()
        let pauses = engine.pauses
        engine.pauseWithoutRequest()
        engine.play(unlessPausedSince: pauses)
        XCTAssertGreaterThan(engine.player.rate, 0)
        engine.pause()
    }
}
