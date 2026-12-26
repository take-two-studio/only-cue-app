import XCTest
@testable import OnlyCue

/// #898 — which open document the console drives.
@MainActor
final class MA2FollowCoordinatorTests: XCTestCase {

    private let coordinator = MA2FollowCoordinator()
    private let first = MA2FollowPlayer()
    private let second = MA2FollowPlayer()
    private let message = MSCMessage.go(cueThousandths: 1000, executor: MSCExecutor(page: 1, number: 1))

    override func setUp() async throws {
        for player in [first, second] {
            player.connect(document: CueListDocument(), engine: PlayerEngine()) { _ in false }
        }
    }

    func test_nobodyFollowsByDefault() {
        XCTAssertFalse(coordinator.isFollowing(first))
        XCTAssertNil(coordinator.receive(message))
    }

    func test_theFollowerGetsTheMessage() {
        coordinator.toggle(first)
        XCTAssertTrue(coordinator.isFollowing(first))
        XCTAssertEqual(coordinator.receive(message), .ignore(.noSong))
        coordinator.toggle(first)
        XCTAssertNil(coordinator.receive(message))
    }

    func test_followingInOneWindow_stopsTheOther() {
        coordinator.toggle(first)
        coordinator.toggle(second)
        XCTAssertFalse(coordinator.isFollowing(first))
        XCTAssertTrue(coordinator.isFollowing(second))
    }

    func test_closingTheFollowersWindow_stopsFollowing() {
        coordinator.toggle(first)
        coordinator.stop(first)
        XCTAssertNil(coordinator.receive(message))
    }

    func test_closingAnotherWindow_keepsFollowing() {
        coordinator.toggle(first)
        coordinator.stop(second)
        XCTAssertTrue(coordinator.isFollowing(first))
    }

    /// The button shows only the error then, so nothing would say it is still on.
    func test_aReceiverThatStopsListening_stopsFollowing() {
        for status in [MSCReceiver.Status.off, .failed(.portInUse(6004))] {
            coordinator.toggle(first)
            coordinator.receiverChanged(to: status)
            XCTAssertFalse(coordinator.isFollowing(first), "\(status)")
        }
    }

    func test_anotherPort_keepsFollowing() {
        coordinator.toggle(first)
        coordinator.receiverChanged(to: .listening(port: 6005))
        XCTAssertTrue(coordinator.isFollowing(first))
    }

    // MARK: - Button

    func test_buttonState() {
        typealias State = MA2FollowPill.State
        XCTAssertEqual(State(status: .off, isFollowing: false), .unavailable)
        XCTAssertEqual(State(status: .listening(port: 6004), isFollowing: false), .off)
        XCTAssertEqual(State(status: .listening(port: 6004), isFollowing: true), .on)
        XCTAssertEqual(State(status: .failed(.portInUse(6004)), isFollowing: true), .failed(.portInUse(6004)))
    }

    // MARK: - Monitor

    func test_monitor_showsWhatEachMessageDid() async throws {
        let receiver = MSCReceiver(bindAddress: INADDR_LOOPBACK)
        defer { receiver.update(enabled: false, port: 0) }
        receiver.onMessage = { [coordinator] in coordinator.receive($0) }
        let port = try LoopbackUDP.freePort()
        receiver.update(enabled: true, port: port)
        let console = try LoopbackUDP()

        console.send(MSCCapture.goCue6, to: port)
        try await wait(until: receiver.entries.count == 1, "the first message")
        coordinator.toggle(first)
        console.send(MSCCapture.goCue6, to: port)
        console.send(MSCCapture.pause, to: port)
        try await wait(until: receiver.entries.count == 3, "all three messages")
        XCTAssertEqual(receiver.entries.map(\.decision), [.ignore(.notGo), .ignore(.noSong), nil])
        XCTAssertEqual(receiver.entries.map(\.resultText.isEmpty), [true, false, false])
    }

    func test_everyResult_hasItsOwnText() {
        let decisions: [MA2FollowDecision?] = [nil, .seekAndPlay(itemID: UUID(), time: 1)]
            + MA2FollowDecision.IgnoreReason.allCases.filter { $0 != .notGo }.map { .ignore($0) }
        let texts = decisions.map {
            MSCMonitorEntry(id: 0, date: .now, sender: "", message: message, decision: $0).resultText
        }
        XCTAssertFalse(texts.contains(""))
        XCTAssertEqual(Set(texts).count, texts.count)
    }
}
