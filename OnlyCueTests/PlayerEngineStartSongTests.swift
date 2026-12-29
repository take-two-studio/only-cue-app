import XCTest
@testable import OnlyCue

/// #941 — the engine knows that the next song is on its way before it plays.
@MainActor
final class PlayerEngineStartSongTests: XCTestCase {

    func test_isStartingSong_fromTheCallUntilTheWorkIsDone() async {
        let engine = PlayerEngine()
        let load = Gate()
        XCTAssertFalse(engine.isStartingSong)

        let change = engine.startSong { await load.wait() }

        XCTAssertTrue(engine.isStartingSong, "from the call on, not from when the work first runs")
        load.open()
        await change.value
        XCTAssertFalse(engine.isStartingSong)
    }

    /// Next Song twice in a row: the first load is dropped and ends early.
    func test_isStartingSong_untilTheLastOfTwoIsDone() async {
        let engine = PlayerEngine()
        let first = Gate(), second = Gate()
        let firstChange = engine.startSong { await first.wait() }
        let secondChange = engine.startSong { await second.wait() }

        first.open()
        await firstChange.value
        XCTAssertTrue(engine.isStartingSong)

        second.open()
        await secondChange.value
        XCTAssertFalse(engine.isStartingSong)
    }
}
