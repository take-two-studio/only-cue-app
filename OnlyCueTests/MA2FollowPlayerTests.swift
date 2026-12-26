import AVFoundation
import Combine
import XCTest
@testable import OnlyCue

/// #898 — what a console Go does to the player, with real files and a real
/// `AVPlayer`. Loads are the hard part: the document window also loads a song
/// whenever it becomes active, and a late load would put playback back at zero.
@MainActor
final class MA2FollowPlayerTests: XCTestCase {

    private let document = CueListDocument()
    private let engine = PlayerEngine()
    private let follower = MA2FollowPlayer()
    private var urls: [URL] = []
    private var loads: [String] = []
    /// Holds back loads until it is opened.
    private var gate: Gate?
    /// The position at every moment the player started to run.
    private var starts: [TimeInterval] = []
    private var rateObserver: AnyCancellable?

    override func setUp() async throws {
        engine.setAudioMuted(true)
        document.model.items = [
            try song("A", exec: (108, 1), cues: [(1, 2), (2, 12), (3, 20)]),
            try song("B", exec: (104, 1), cues: [(1, 5), (2, 15)]),
            try song("C", exec: nil, cues: [])
        ]
        document.model.activeItemID = id("A")
        try await MediaImporter.loadActive(into: document, engine: engine)
        follower.connect(document: document, engine: engine) { [weak self] isWanted in
            await self?.load(isWanted) ?? false
        }
        // `play()` sets the rate twice, so only a change from stopped counts.
        rateObserver = engine.player.publisher(for: \.rate).map { $0 > 0 }.removeDuplicates().sink { [weak self] isRunning in
            MainActor.assumeIsolated {
                guard let self, isRunning else { return }
                self.starts.append(self.engine.player.currentTime().seconds)
            }
        }
    }

    override func tearDown() async throws {
        rateObserver = nil
        gate?.open()
        follower.disconnect()
        await engine.unload()
        urls.forEach { try? FileManager.default.removeItem(at: $0) }
    }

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

    // MARK: - Helpers

    @discardableResult
    private func go(_ cue: Int, _ page: Int) -> MA2FollowDecision? {
        follower.follow(.go(cueThousandths: cue * 1000, executor: MSCExecutor(page: page, number: 1)))
    }

    private func load(_ isWanted: @escaping @MainActor () -> Bool) async -> Bool {
        loads.append(document.model.activeItem?.media.displayName ?? "none")
        await gate?.wait()
        do {
            try await MediaImporter.loadActive(into: document, engine: engine, isWanted: isWanted)
            return true
        } catch {
            return false
        }
    }

    private func id(_ name: String) -> MediaItem.ID {
        document.model.items.first { $0.media.displayName == name }?.id ?? UUID()
    }

    private func song(
        _ name: String, exec: (page: Int, number: Int)?, cues: [(number: Double, time: TimeInterval)]
    ) throws -> MediaItem {
        let url = try SilentAudioFixture.makeWAV(duration: 30)
        urls.append(url)
        let typeID = try XCTUnwrap(document.model.cuePointTypes.first).id
        var item = MediaItem(
            id: UUID(),
            media: MediaReference(displayName: name, kind: .audio, duration: 30, bookmarkData: try Bookmarks.create(for: url)),
            cues: cues.map { cue in
                Cue(id: UUID(), typeID: typeID, cueNumber: cue.number, name: "", time: cue.time, notes: "", fadeTime: .zero)
            }
        )
        item.ma2PushTarget = exec.map {
            UITestSeedHandler.pushTarget(page: $0.page, number: $0.number)
        }
        return item
    }

    private func waitUntilPlaying(from time: TimeInterval, file: StaticString = #filePath, line: UInt = #line) async throws {
        try await wait(
            until: engine.isPlaying && (time..<time + 2).contains(engine.currentTime),
            "playback from \(time) s",
            timeout: 5,
            file: file,
            line: line
        )
    }

    /// Long enough for a load, a seek and a few player ticks.
    private func settle() async {
        try? await Task.sleep(for: .milliseconds(300))
    }
}

/// Lets a test decide when a load goes on.
@MainActor
private final class Gate {
    private var isOpen = false
    private var waiting: [CheckedContinuation<Void, Never>] = []

    func wait() async {
        guard !isOpen else { return }
        await withCheckedContinuation { waiting.append($0) }
    }

    func open() {
        isOpen = true
        waiting.forEach { $0.resume() }
        waiting = []
    }
}
