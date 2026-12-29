import AVFoundation
import Combine
import Observation
import XCTest
@testable import OnlyCue

/// #941 — the engine knows that the next song is on its way before it plays.
@MainActor
final class PlayerEngineStartSongTests: XCTestCase {

    func test_isPlayingOrStartingSong_fromTheCallUntilTheWorkIsDone() async {
        let engine = PlayerEngine()
        let (load, loaded) = AsyncStream<Void>.makeStream()
        XCTAssertFalse(engine.isPlayingOrStartingSong)

        let change = engine.startSong { for await _ in load {} }

        XCTAssertTrue(engine.isPlayingOrStartingSong, "from the call on, not from when the work first runs")
        loaded.finish()
        await change.value
        XCTAssertFalse(engine.isPlayingOrStartingSong)
    }

    /// Next Song twice in a row: the first load is dropped and ends early.
    func test_isPlayingOrStartingSong_untilTheLastOfTwoIsDone() async {
        let engine = PlayerEngine()
        let (first, firstLoaded) = AsyncStream<Void>.makeStream()
        let (second, secondLoaded) = AsyncStream<Void>.makeStream()
        let firstChange = engine.startSong { for await _ in first {} }
        let secondChange = engine.startSong { for await _ in second {} }

        firstLoaded.finish()
        await firstChange.value
        XCTAssertTrue(engine.isPlayingOrStartingSong)

        secondLoaded.finish()
        await secondChange.value
        XCTAssertFalse(engine.isPlayingOrStartingSong)
    }

    /// The show is over, or waits for the operator: a click may choose a song.
    func test_onceASongHasEnded_nothingIsPlaying() async throws {
        let engine = PlayerEngine()
        await engine.load(asset: try makeAsset(duration: 0.3))
        let ended = expectation(description: "the song ends")
        let observation = engine.mediaDidReachEnd.sink { ended.fulfill() }
        engine.play()
        XCTAssertTrue(engine.isPlayingOrStartingSong)

        await fulfillment(of: [ended], timeout: 5)

        XCTAssertFalse(engine.isPlayingOrStartingSong)
        observation.cancel()
    }

    // MARK: - The window loads the new song too

    // Making a song active also makes `DocumentView` load it, so each change of
    // song loads twice, and either load can be the late one.

    func test_whenTheOtherLoadTakesOver_theSongIsStillOnItsWay() async throws {
        let asset = try makeAsset()
        let engine = PlayerEngine()
        let (first, firstPrepared) = AsyncStream<Void>.makeStream()
        let (second, secondPrepared) = AsyncStream<Void>.makeStream()
        var preparations = [first, second]
        engine.prepareItem = { _, _ in for await _ in preparations.removeFirst() {} }

        let change = engine.startSong {
            await engine.load(asset: asset)
            engine.play()
        }
        await Task.yield()
        let otherLoad = Task { await engine.load(asset: asset) }
        await Task.yield()
        firstPrepared.finish()
        await change.value

        XCTAssertFalse(engine.isPlaying, "playback waits for the load that took over")
        XCTAssertTrue(engine.isPlayingOrStartingSong)
        secondPrepared.finish()
        await otherLoad.value
        XCTAssertTrue(engine.isPlaying)
    }

    func test_whenTheOtherLoadIsLate_theSongStillPlays() async throws {
        let asset = try makeAsset()
        let engine = PlayerEngine()
        await engine.load(asset: asset)
        engine.play()

        // Looked at right when the new item goes in, before the engine reads the
        // player's rate again. Its timer may be first, so more than one try.
        var seen: (isPlaying: Bool, counts: Bool)?
        for _ in 0..<20 where seen?.isPlaying != false {
            withObservationTracking { _ = engine.loadedItem } onChange: {
                Task { @MainActor in seen = (engine.isPlaying, engine.isPlayingOrStartingSong) }
            }
            await engine.load(asset: asset)
            await Task.yield()
        }

        XCTAssertEqual(seen?.isPlaying, false, "the late load should have reset the rate")
        XCTAssertEqual(seen?.counts, true)
    }

    private func makeAsset(duration: TimeInterval = 5) throws -> AVURLAsset {
        let url = try SilentAudioFixture.makeWAV(duration: duration)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        return AVURLAsset(url: url)
    }
}
