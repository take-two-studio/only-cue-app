import XCTest
@testable import OnlyCue

/// #941 — the engine knows that the next song is on its way before it plays.
@MainActor
final class PlayerEngineStartSongTests: XCTestCase {

    func test_isStartingSong_fromTheCallUntilTheWorkIsDone() async {
        let engine = PlayerEngine()
        let (load, loaded) = AsyncStream<Void>.makeStream()
        XCTAssertFalse(engine.isStartingSong)

        let change = engine.startSong { for await _ in load {} }

        XCTAssertTrue(engine.isStartingSong, "from the call on, not from when the work first runs")
        loaded.finish()
        await change.value
        XCTAssertFalse(engine.isStartingSong)
    }

    /// Next Song twice in a row: the first load is dropped and ends early.
    func test_isStartingSong_untilTheLastOfTwoIsDone() async {
        let engine = PlayerEngine()
        let (first, firstLoaded) = AsyncStream<Void>.makeStream()
        let (second, secondLoaded) = AsyncStream<Void>.makeStream()
        let firstChange = engine.startSong { for await _ in first {} }
        let secondChange = engine.startSong { for await _ in second {} }

        firstLoaded.finish()
        await firstChange.value
        XCTAssertTrue(engine.isStartingSong)

        secondLoaded.finish()
        await secondChange.value
        XCTAssertFalse(engine.isStartingSong)
    }
}
