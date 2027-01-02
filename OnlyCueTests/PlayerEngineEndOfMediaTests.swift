import AVFoundation
import Combine
import XCTest
@testable import OnlyCue

@MainActor
final class PlayerEngineEndOfMediaTests: XCTestCase {

    private var cancellables: Set<AnyCancellable> = []
    private var fixtureURLs: [URL] = []

    override func tearDown() {
        cancellables.removeAll()
        for url in fixtureURLs {
            try? FileManager.default.removeItem(at: url)
        }
        fixtureURLs.removeAll()
        super.tearDown()
    }

    private func makeAsset(duration: TimeInterval = 1) throws -> AVURLAsset {
        let url = try SilentAudioFixture.makeWAV(duration: duration)
        fixtureURLs.append(url)
        return AVURLAsset(url: url)
    }

    func test_publishesWhenAVPlayerItemEndsNaturally() async throws {
        let engine = PlayerEngine()
        await engine.load(asset: try makeAsset())

        let received = expectation(description: "mediaDidReachEnd fires")
        engine.mediaDidReachEnd
            .sink { received.fulfill() }
            .store(in: &cancellables)

        guard let item = engine.player.currentItem else {
            return XCTFail("expected a loaded AVPlayerItem")
        }
        NotificationCenter.default.post(
            name: AVPlayerItem.didPlayToEndTimeNotification,
            object: item
        )

        await fulfillment(of: [received], timeout: 1)
    }

    func test_doesNotPublishForADifferentItem() async throws {
        let engine = PlayerEngine()
        await engine.load(asset: try makeAsset())

        var fired = false
        engine.mediaDidReachEnd
            .sink { fired = true }
            .store(in: &cancellables)

        let strangerItem = AVPlayerItem(asset: try makeAsset())
        NotificationCenter.default.post(
            name: AVPlayerItem.didPlayToEndTimeNotification,
            object: strangerItem
        )

        try? await Task.sleep(nanoseconds: 50_000_000)
        XCTAssertFalse(fired)
    }

    func test_resubscribesAfterReload() async throws {
        let engine = PlayerEngine()
        await engine.load(asset: try makeAsset())
        await engine.load(asset: try makeAsset())

        let received = expectation(description: "fires for the second item")
        engine.mediaDidReachEnd
            .sink { received.fulfill() }
            .store(in: &cancellables)

        guard let item = engine.player.currentItem else {
            return XCTFail("expected a loaded AVPlayerItem")
        }
        NotificationCenter.default.post(
            name: AVPlayerItem.didPlayToEndTimeNotification,
            object: item
        )

        await fulfillment(of: [received], timeout: 1)
    }

    // MARK: - The transport after the end (#965)

    /// LTC and MTC output follow `isPlaying`: while it stays true they keep sending.
    func test_whenASongEnds_nothingIsPlaying() async throws {
        let engine = PlayerEngine()
        var isPlayingAtTheEnd: Bool?
        engine.mediaDidReachEnd
            .sink { isPlayingAtTheEnd = engine.isPlaying }
            .store(in: &cancellables)

        try await playToTheEnd(engine)

        XCTAssertEqual(isPlayingAtTheEnd, false, "Auto-Next and Loop start from a stopped player")
        XCTAssertFalse(engine.isPlaying)
    }

    /// The player would stop again at once without saying so, and leave timecode running.
    func test_playAtTheEnd_doesNothing() async throws {
        let engine = PlayerEngine()
        try await playToTheEnd(engine)

        engine.pause()
        engine.play()

        XCTAssertFalse(engine.isPlaying)
        XCTAssertFalse(engine.isPlayingOrStartingSong)
        engine.setPlaybackRate(1.5)
        XCTAssertEqual(engine.player.rate, 0, "nor does a new speed start it")
    }

    /// What Loop, GO and a click on the waveform do.
    func test_afterTheEnd_seekingBackPlaysAgain() async throws {
        let engine = PlayerEngine()
        try await playToTheEnd(engine)

        await engine.seek(to: 0)
        engine.play()

        XCTAssertTrue(engine.isPlaying)
        XCTAssertGreaterThan(engine.player.rate, 0)
    }

    /// The report of the end is queued, so a seek can begin before it arrives.
    func test_whenTheEndIsReportedDuringASeek_playStillWorks() async throws {
        let engine = PlayerEngine()
        await engine.load(asset: try makeAsset())
        let item = try XCTUnwrap(engine.player.currentItem)

        // Now and then the seek is done before the report can go out. Then try again.
        var isReportedInTime = false
        for _ in 0..<50 where !isReportedInTime {
            await engine.seek(to: 0.5)
            var isSeeking = true
            let seek = Task {
                await engine.seek(to: 0)
                isSeeking = false
            }
            await Task.yield()
            isReportedInTime = isSeeking
            if isSeeking {
                NotificationCenter.default.post(name: AVPlayerItem.didPlayToEndTimeNotification, object: item)
            }
            await seek.value
        }
        XCTAssertTrue(isReportedInTime, "no seek took long enough")
        engine.play()

        XCTAssertTrue(engine.isPlaying)
    }

    /// What Auto-Next and Next Song do.
    func test_afterTheEnd_theNextSongPlays() async throws {
        let engine = PlayerEngine()
        try await playToTheEnd(engine)

        await engine.load(asset: try makeAsset())
        engine.play()

        XCTAssertTrue(engine.isPlaying)
        XCTAssertGreaterThan(engine.player.rate, 0)
    }

    /// Pressing Play while the next song is being prepared still counts.
    func test_afterTheEnd_playWaitsForTheNextSong() async throws {
        let engine = PlayerEngine()
        try await playToTheEnd(engine)
        let (preparation, prepared) = AsyncStream<Void>.makeStream()
        engine.prepareItem = { _, _ in for await _ in preparation {} }
        let next = try makeAsset()
        let load = Task { await engine.load(asset: next) }
        await Task.yield()

        engine.play()
        prepared.finish()
        await load.value

        XCTAssertTrue(engine.isPlaying)
    }

    private func playToTheEnd(_ engine: PlayerEngine) async throws {
        await engine.load(asset: try makeAsset(duration: 0.3))
        let ended = expectation(description: "the song ends")
        let observation = engine.mediaDidReachEnd.sink { ended.fulfill() }
        engine.play()
        XCTAssertTrue(engine.isPlaying)
        await fulfillment(of: [ended], timeout: 5)
        observation.cancel()
    }
}
