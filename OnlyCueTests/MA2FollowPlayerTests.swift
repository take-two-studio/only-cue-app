import XCTest
@testable import OnlyCue

/// #898 — what a console Go does to the player. Loads are the hard part: the
/// document window also loads a song whenever it becomes active, and a late load
/// would put playback back at zero.
final class MA2FollowPlayerTests: MA2FollowPlayerTestCase {

    // MARK: - Jumping

    func test_go_seeksToTheCueAndPlays() async throws {
        XCTAssertEqual(go(2, 108), .seekAndPlay(itemID: id("A"), time: 12))
        try await waitUntilPlaying(from: 12)
        XCTAssertEqual(loads, [], "the song was already loaded")
    }

    func test_goForAnotherSong_switchesAndPlaysFromTheCue() async throws {
        go(1, 104)
        try await waitUntilPlaying(from: 5)
        XCTAssertEqual(document.model.activeItemID, id("B"))
        XCTAssertEqual(engine.loadedClipID, id("B"))
    }

    func test_songSwitch_neverPlaysFromTheWrongPositionFirst() async throws {
        await engine.seek(to: 20)
        engine.play()
        try await waitUntilPlaying(from: 20.1)
        starts = []
        go(1, 104)
        try await waitUntilPlaying(from: 5)
        XCTAssertEqual(try XCTUnwrap(starts.first), 5, accuracy: 0.05)
    }

    func test_ignoredMessages_moveNothing() async throws {
        XCTAssertEqual(go(9, 108), .ignore(.noCue))
        XCTAssertEqual(go(1, 7), .ignore(.noSong))
        XCTAssertEqual(follower.follow(.other(command: 2)), .ignore(.notGo))
        await settle()
        XCTAssertEqual(engine.currentTime, 0)
        XCTAssertFalse(engine.isPlaying)
    }

    // MARK: - A newer Go

    func test_newerGo_replacesOneStillLoading() async throws {
        gate = Gate()
        go(1, 104)
        go(2, 104)
        gate?.open()
        try await waitUntilPlaying(from: 15)
        XCTAssertEqual(starts.count, 1)
        XCTAssertEqual(loads, ["B"], "the same song is not loaded twice")
    }

    func test_newerGoForTheFirstSong_replacesASongSwitch() async throws {
        gate = Gate()
        go(1, 104)
        go(2, 108)
        gate?.open()
        try await waitUntilPlaying(from: 12)
        await settle()
        XCTAssertEqual(document.model.activeItemID, id("A"))
        XCTAssertEqual(engine.loadedClipID, id("A"))
        XCTAssertEqual(starts.count, 1)
    }

    /// The player still reports the old song and position while B loads.
    func test_whileLoading_theTargetCountsAsTheCurrentPosition() async throws {
        gate = Gate()
        go(1, 104)
        XCTAssertEqual(go(1, 104), .ignore(.echo))
        XCTAssertEqual(go(2, 104), .seekAndPlay(itemID: id("B"), time: 15))
        gate?.open()
        try await waitUntilPlaying(from: 15)
    }

    // MARK: - Sharing loads with the document window

    /// SwiftUI reloads the active song after every switch.
    func test_theWindowsOwnReload_doesNotRestartTheSong() async throws {
        go(1, 104)
        await follower.reload(id("B")) { await self.load($0) }
        try await waitUntilPlaying(from: 5)
        await settle()
        XCTAssertEqual(loads, ["B"])
        XCTAssertGreaterThanOrEqual(engine.currentTime, 5)
    }

    func test_choosingAnotherSongWhileLoading_cancelsTheJump() async throws {
        gate = Gate()
        go(1, 104)
        document.model.activeItemID = id("C")
        gate?.open()
        await follower.reload(id("C")) { await self.load($0) }
        await settle()
        XCTAssertEqual(engine.loadedClipID, id("C"))
        XCTAssertEqual(starts, [])
        XCTAssertEqual(engine.currentTime, 0)
    }

    func test_aSlowReloadOfTheSameSong_doesNotUndoTheJump() async throws {
        document.model.activeItemID = id("B")
        let slow = Gate()
        let reload = Task {
            await self.follower.reload(self.id("B")) { isWanted in
                await slow.wait()
                return await self.load(isWanted)
            }
        }
        await settle()
        go(1, 104)
        try await waitUntilPlaying(from: 5)
        slow.open()
        await reload.value
        await settle()
        XCTAssertGreaterThanOrEqual(engine.currentTime, 5)
        XCTAssertTrue(engine.isPlaying)
    }

    func test_aReloadAfterTheSwitch_loadsAgain() async throws {
        go(1, 104)
        await follower.reload(id("B")) { await self.load($0) }
        try await waitUntilPlaying(from: 5)
        for name in ["A", "B"] {
            document.model.activeItemID = id(name)
            await follower.reload(id(name)) { await self.load($0) }
            XCTAssertEqual(engine.loadedClipID, id(name))
        }
    }

    // MARK: - Stopping

    func test_missingMedia_staysSilentAndTheNextGoWorks() async throws {
        try FileManager.default.removeItem(at: urls[1])
        go(1, 104)
        await settle()
        XCTAssertEqual(loads, ["B"])
        XCTAssertEqual(starts, [])
        go(2, 108)
        try await waitUntilPlaying(from: 12)
    }

    func test_cancel_stopsTheJumpButFinishesTheSongSwitch() async throws {
        gate = Gate()
        go(1, 104)
        follower.cancel()
        await follower.reload(id("B")) { await self.load($0) }
        gate?.open()
        await settle()
        XCTAssertEqual(starts, [])
        XCTAssertEqual(engine.loadedClipID, id("B"), "the song on screen is the one in the player")
        XCTAssertEqual(engine.currentTime, 0)
    }

    func test_afterDisconnect_messagesDoNothing() async throws {
        follower.disconnect()
        XCTAssertNil(go(2, 108))
        await settle()
        XCTAssertEqual(starts, [])
    }
}
