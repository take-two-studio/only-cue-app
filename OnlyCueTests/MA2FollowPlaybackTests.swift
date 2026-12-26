import Observation
import XCTest
@testable import OnlyCue

/// #898 — a console Go meeting the operator's own actions, late echoes and
/// "Pause at each cue".
final class MA2FollowPlaybackTests: MA2FollowPlayerTestCase {

    // MARK: - The operator, while a song loads

    func test_pausingWhileLoading_landsOnTheCueWithoutPlaying() async throws {
        gate = Gate()
        go(1, 104)
        engine.pause()
        gate?.open()
        try await wait(until: engine.loadedClipID == id("B") && engine.currentTime == 5, "the cue in song B")
        await settle()
        XCTAssertEqual(starts, [])
        XCTAssertFalse(engine.isPlaying)
    }

    /// Space, the transport button, the Mini Player and MIDI all toggle.
    func test_togglingWhileLoading_landsOnTheCueWithoutPlaying() async throws {
        gate = Gate()
        go(1, 104)
        engine.toggle()
        gate?.open()
        try await wait(until: engine.loadedClipID == id("B") && engine.currentTime == 5, "the cue in song B")
        await settle()
        XCTAssertEqual(starts, [])
    }

    func test_togglingTwiceWhileLoading_plays() async throws {
        gate = Gate()
        go(1, 104)
        engine.toggle()
        engine.toggle()
        gate?.open()
        try await waitUntilPlaying(from: 5)
    }

    func test_movingWhileLoading_replacesTheLanding() async throws {
        gate = Gate()
        go(1, 104)
        await engine.seek(to: 9)
        gate?.open()
        try await waitUntilPlaying(from: 9)
        XCTAssertEqual(engine.loadedClipID, id("B"))
        XCTAssertEqual(try XCTUnwrap(starts.first), 9, accuracy: 0.05)
    }

    func test_stoppingWhileLoading_staysAtTheStart() async throws {
        gate = Gate()
        go(1, 104)
        engine.pause()
        await engine.seek(to: 0)
        gate?.open()
        try await wait(until: engine.loadedClipID == id("B"), "song B")
        await settle()
        XCTAssertEqual(engine.currentTime, 0)
        XCTAssertEqual(starts, [])
    }

    func test_movingBeforeAJumpInTheSameSongLands_replacesTheLanding() async throws {
        go(3, 108)
        await engine.seek(to: 8)
        try await waitUntilPlaying(from: 8)
        XCTAssertLessThan(engine.currentTime, 10)
    }

    /// Next Cue and the timecode outputs read the position with the new song.
    func test_whileLoading_thePositionIsTheLanding() async throws {
        await engine.seek(to: 20)
        gate = Gate()
        go(1, 104)
        XCTAssertEqual(engine.currentTime, 5)
        await settle()
        XCTAssertEqual(engine.currentTime, 5)
    }

    func test_aMissingFile_putsThePositionBack() async throws {
        await engine.seek(to: 20)
        try FileManager.default.removeItem(at: urls[1])
        gate = Gate()
        go(1, 104)
        XCTAssertEqual(engine.currentTime, 5)
        gate?.open()
        try await wait(until: engine.currentTime == 20, "the position in the song still loaded")
        XCTAssertEqual(starts, [])
    }

    /// The buttons show what a click would undo.
    func test_whileLoading_theButtonsShowThatPlaybackIsComing() async throws {
        gate = Gate()
        go(1, 104)
        XCTAssertFalse(engine.isPlaying)
        XCTAssertTrue(engine.isPlayingOrStarting)
        let updated = expectation(description: "the buttons update")
        withObservationTracking { _ = engine.isPlayingOrStarting } onChange: { updated.fulfill() }
        engine.toggle()
        await fulfillment(of: [updated], timeout: 1)
        XCTAssertFalse(engine.isPlayingOrStarting)
    }

    /// The Mini Player bar and MIDI faders turn a fraction of it into a position.
    func test_whileLoading_theDurationIsTheNewSongs() async throws {
        try await wait(until: engine.duration == 30, "song A's length")
        document.model.items[1].media.duration = 18
        gate = Gate()
        go(1, 104)
        XCTAssertEqual(engine.duration, 18)
        try FileManager.default.removeItem(at: urls[1])
        gate?.open()
        try await wait(until: engine.duration == 30, "song A's length, as it is still loaded")
    }

    func test_aMissingFileWithNothingLoaded_leavesNoDuration() async throws {
        await engine.unload()
        try FileManager.default.removeItem(at: urls[1])
        go(1, 104)
        XCTAssertEqual(engine.duration, 30)
        try await wait(until: engine.duration == 0, "no length without a song")
    }

    /// The seek ends after the jump has begun, and must not report its target.
    func test_aSeekStillRunningWhenTheConsoleGoes_isForgotten() async throws {
        let seek = Task { await engine.seek(to: 25) }
        await Task.yield()
        gate = Gate()
        go(1, 104)
        await seek.value
        XCTAssertEqual(engine.currentTime, 5)
    }

    // MARK: - Turning Follow off before the landing

    func test_movingAndThenUnfollowing_keepsTheMove() async throws {
        gate = Gate()
        go(1, 104)
        await engine.seek(to: 9)
        follower.cancel()
        gate?.open()
        try await waitUntilPlaying(from: 9)
        XCTAssertEqual(engine.loadedClipID, id("B"))
    }

    func test_movingInTheSameSongAndThenUnfollowing_keepsTheMove() async throws {
        go(3, 108)
        await engine.seek(to: 8)
        follower.cancel()
        try await waitUntilPlaying(from: 8)
        XCTAssertLessThan(engine.currentTime, 10)
    }

    /// OnlyCue's own GO seeks and then plays. That `play()` can come after the
    /// console's Go without the operator having touched the jump.
    func test_anOlderGoEndingDuringTheJump_doesNotKeepIt() async throws {
        let ownGo = Task {
            await engine.seek(to: 12)
            engine.play()
        }
        await Task.yield()
        gate = Gate()
        go(1, 104)
        await ownGo.value
        follower.cancel()
        gate?.open()
        try await wait(until: engine.loadedClipID == id("B"), "song B")
        await settle()
        XCTAssertEqual(starts, [])
    }

    /// A newer Go replaces what the operator did before it.
    func test_aNewGoAfterMoving_isTheConsolesAgain() async throws {
        gate = Gate()
        go(1, 104)
        await engine.seek(to: 9)
        go(2, 104)
        follower.cancel()
        gate?.open()
        try await wait(until: engine.loadedClipID == id("B"), "song B")
        await settle()
        XCTAssertEqual(starts, [])
        XCTAssertEqual(engine.currentTime, 0)
    }

    func test_playingWhileLoading_doesNotStartTheOldSong() async throws {
        await engine.seek(to: 20)
        gate = Gate()
        go(1, 104)
        engine.play()
        await settle()
        XCTAssertEqual(starts, [])
        gate?.open()
        try await waitUntilPlaying(from: 5)
        XCTAssertEqual(starts.count, 1)
        XCTAssertEqual(try XCTUnwrap(starts.first), 5, accuracy: 0.05)
    }

    func test_afterCancelling_theOperatorCanPlay() async throws {
        go(1, 104)
        follower.cancel()
        try await wait(until: engine.loadedClipID == id("B"), "song B")
        engine.play()
        try await wait(until: starts.count == 1, "playback")
    }

    // MARK: - Sharing loads with the operator's own choices

    /// SwiftUI never sees the switch when the song changes back at once.
    func test_goingBackBeforeTheWindowReloads_doesNotSkipALaterLoad() async throws {
        go(1, 104)
        document.model.activeItemID = id("A")
        await follower.loadForWindow { await self.load($0) }
        document.model.activeItemID = id("B")
        await follower.reload(id("B")) { await self.load($0) }
        XCTAssertEqual(engine.loadedClipID, id("B"))
    }

    /// The window's load for song B starts after the console has gone back to A.
    func test_aReloadForASongNoLongerActive_leavesTheJumpAlone() async throws {
        go(1, 104)
        go(2, 108)
        await follower.reload(id("B")) { await self.load($0) }
        await follower.reload(id("A")) { await self.load($0) }
        try await waitUntilPlaying(from: 12)
        XCTAssertEqual(engine.loadedClipID, id("A"))
    }

    /// The player still holds song A at a time close to song B's cue.
    func test_goForASongTheWindowIsLoading_isNotAnEcho() async throws {
        await engine.seek(to: 5.2)
        engine.play()
        document.model.activeItemID = id("B")
        XCTAssertEqual(go(1, 104), .seekAndPlay(itemID: id("B"), time: 5))
        try await waitUntilPlaying(from: 5)
        XCTAssertEqual(engine.loadedClipID, id("B"))
    }

    // MARK: - Late echoes

    /// The console answers about 60 ms after the cue. Pause at each cue has
    /// stopped playback by then.
    func test_echoArrivingAfterAPause_doesNotRestartPlayback() async throws {
        try await playAcrossCue2()
        engine.pause()
        XCTAssertEqual(go(2, 108), .ignore(.echo))
        try await Task.sleep(for: .milliseconds(600))
        XCTAssertEqual(go(2, 108), .seekAndPlay(itemID: id("A"), time: 12), "no longer an echo")
    }

    func test_echoArrivingAfterMovingAway_doesNotPullPlaybackBack() async throws {
        try await playAcrossCue2()
        await engine.seek(to: 25)
        _ = follower.playbackMoved(from: 12.02, to: 25)
        XCTAssertEqual(go(2, 108), .ignore(.echo))
        XCTAssertEqual(go(3, 108), .seekAndPlay(itemID: id("A"), time: 20))
    }

    private func playAcrossCue2() async throws {
        await engine.seek(to: 11.9)
        engine.play()
        try await waitUntilPlaying(from: 11.95)
        _ = follower.playbackMoved(from: 11.98, to: 12.02)
    }

    // MARK: - Pause at each cue

    /// A jump over cues 1 to 3 is not playback crossing them.
    func test_jumping_doesNotCountAsCrossingCues() async throws {
        XCTAssertEqual(follower.playbackMoved(from: 1, to: 1.1), 1)
        go(3, 108)
        try await waitUntilPlaying(from: 20)
        XCTAssertEqual(follower.playbackMoved(from: 1, to: 1.1), 1, "a last tick from before the jump")
        XCTAssertEqual(follower.playbackMoved(from: 1.1, to: 20.02), 20)
        XCTAssertEqual(follower.playbackMoved(from: 20.02, to: 20.04), 20.02)
    }

    /// The old position plays on until the seek lands.
    func test_cuesPassedBeforeTheLanding_doNotCount() async throws {
        await engine.seek(to: 11.9)
        engine.play()
        go(3, 108)
        XCTAssertEqual(follower.playbackMoved(from: 11.98, to: 12.01), 12.01)
        try await waitUntilPlaying(from: 20)
    }

    /// `AVPlayer` rounds down to 1/600 s, so it reports a time before the cue.
    func test_landingJustBeforeTheCue_doesNotCountAsCrossingIt() async throws {
        document.model.items[0].cues[1].time = 12.3456
        go(2, 108)
        try await waitUntilPlaying(from: 12.3)
        XCTAssertEqual(follower.playbackMoved(from: 1, to: 12.345), 12.3456)
        XCTAssertEqual(follower.playbackMoved(from: 12.345, to: 12.350), 12.3456)
    }

    func test_playingUpToTheCueAgainLater_countsAsCrossingIt() async throws {
        go(2, 108)
        try await waitUntilPlaying(from: 12)
        try await Task.sleep(for: .milliseconds(1100))
        XCTAssertEqual(follower.playbackMoved(from: 11.99, to: 12.01), 11.99)
    }

    /// LTC is only re-cued for moves over a second, unless it knows of a jump.
    func test_aJump_isCountedForTheTimecodeOutput() async throws {
        let before = engine.jumpCount
        go(2, 108)
        try await waitUntilPlaying(from: 12)
        XCTAssertEqual(engine.jumpCount, before + 1)
        await engine.seek(to: 3)
        XCTAssertEqual(engine.jumpCount, before + 1)
    }
}
