import AVFoundation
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

        // Observed right when the new item goes in: a moment later the engine has
        // read the player's rate again.
        var answer: Bool?
        withObservationTracking { _ = engine.loadedItem } onChange: {
            Task { @MainActor in answer = engine.isPlayingOrStartingSong }
        }
        await engine.load(asset: asset)
        while answer == nil { await Task.yield() }

        XCTAssertEqual(answer, true)
    }

    private func makeAsset() throws -> AVURLAsset {
        let url = try SilentAudioFixture.makeWAV(duration: 5)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        return AVURLAsset(url: url)
    }
}
