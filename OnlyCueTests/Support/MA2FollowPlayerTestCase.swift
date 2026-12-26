import AVFoundation
import Combine
import XCTest
@testable import OnlyCue

/// Three songs on real files, a real `AVPlayer`, and the window's follower (#898).
@MainActor
class MA2FollowPlayerTestCase: XCTestCase {

    let document = CueListDocument()
    let engine = PlayerEngine()
    let follower = MA2FollowPlayer()
    var urls: [URL] = []
    var loads: [String] = []
    /// Holds back loads until it is opened.
    var gate: Gate?
    /// The position at every moment the player started to run.
    var starts: [TimeInterval] = []
    var rateObserver: AnyCancellable?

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

    @discardableResult
    func go(_ cue: Int, _ page: Int) -> MA2FollowDecision? {
        follower.follow(.go(cueThousandths: cue * 1000, executor: MSCExecutor(page: page, number: 1)))
    }

    func load(_ isWanted: @escaping @MainActor () -> Bool) async -> Bool {
        loads.append(document.model.activeItem?.media.displayName ?? "none")
        await gate?.wait()
        do {
            try await MediaImporter.loadActive(into: document, engine: engine, isWanted: isWanted)
            return true
        } catch {
            return false
        }
    }

    func id(_ name: String) -> MediaItem.ID {
        document.model.items.first { $0.media.displayName == name }?.id ?? UUID()
    }

    func song(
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

    func waitUntilPlaying(from time: TimeInterval, file: StaticString = #filePath, line: UInt = #line) async throws {
        try await wait(
            until: engine.isPlaying && (time..<time + 2).contains(engine.currentTime),
            "playback from \(time) s",
            timeout: 5,
            file: file,
            line: line
        )
    }

    /// Long enough for a load, a seek and a few player ticks.
    func settle() async {
        try? await Task.sleep(for: .milliseconds(300))
    }
}

/// Lets a test decide when a load goes on.
@MainActor
final class Gate {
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
