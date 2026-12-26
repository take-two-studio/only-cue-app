import XCTest
@testable import OnlyCue

/// #897 — the app-wide MSC receiver, over real loopback sockets.
@MainActor
final class MSCReceiverTests: XCTestCase {

    private let receiver = MSCReceiver(bindAddress: INADDR_LOOPBACK)

    override func tearDown() async throws {
        receiver.update(enabled: false, port: 0)
    }

    private func startReceiving() throws -> (console: LoopbackUDP, port: Int) {
        let port = try LoopbackUDP.freePort()
        receiver.update(enabled: true, port: port)
        return (try LoopbackUDP(), port)
    }

    private func go(_ cue: Int) -> Data {
        MSCPack.command(0x01, MSCPack.fields("\(cue).000", "1.108"))
    }

    private func wait(
        until condition: @autoclosure () -> Bool,
        _ what: String,
        file: StaticString = #filePath,
        line: UInt = #line
    ) async throws {
        let deadline = Date().addingTimeInterval(3)
        while !condition(), Date() < deadline { try await Task.sleep(for: .milliseconds(5)) }
        XCTAssertTrue(condition(), "timed out waiting for \(what)", file: file, line: line)
    }

    private func cues() -> [Int] {
        receiver.entries.compactMap {
            if case .go(let cue, _) = $0.message { cue / 1000 } else { nil }
        }
    }

    // MARK: - Receiving

    /// The case `NWListener` failed against the console: it delivered only the
    /// first datagram from a sender.
    func test_everyDatagramFromOneSender_arrivesInOrder() async throws {
        let (console, port) = try startReceiving()
        for cue in 1...20 { console.send(go(cue), to: port) }
        try await wait(until: receiver.entries.count >= 20, "20 messages")
        XCTAssertEqual(cues(), Array((1...20).reversed()), "newest first")
        XCTAssertEqual(receiver.entries.first?.sender, "127.0.0.1")
    }

    func test_unreadableDatagrams_areSkipped() async throws {
        let (console, port) = try startReceiving()
        console.send(Data(), to: port)
        console.send(Data("hello".utf8), to: port)
        console.send(Data(repeating: 0xF0, count: 4000), to: port)
        console.send(go(7), to: port)
        try await wait(until: !receiver.entries.isEmpty, "the message after the noise")
        XCTAssertEqual(cues(), [7])
    }

    func test_onlyTheNewest50_areKept() async throws {
        let (console, port) = try startReceiving()
        for cue in 1...60 { console.send(go(cue), to: port) }
        try await wait(until: cues().first == 60, "the last message")
        XCTAssertEqual(cues(), Array((11...60).reversed()))
        XCTAssertEqual(Set(receiver.entries.map(\.id)).count, 50)
    }

    func test_clear_emptiesTheListAndKeepsReceiving() async throws {
        let (console, port) = try startReceiving()
        console.send(go(1), to: port)
        try await wait(until: receiver.entries.count == 1, "the first message")
        receiver.clear()
        XCTAssertTrue(receiver.entries.isEmpty)
        console.send(go(2), to: port)
        try await wait(until: cues() == [2], "a message after clearing")
    }

    // MARK: - Settings

    func test_hasReceived_staysTrueAfterClear() async throws {
        let (console, port) = try startReceiving()
        XCTAssertFalse(receiver.hasReceived)
        console.send(go(1), to: port)
        try await wait(until: !receiver.entries.isEmpty, "the first message")
        receiver.clear()
        XCTAssertTrue(receiver.hasReceived)
    }

    func test_onlyFailuresThatCanPass_offerARetry() {
        XCTAssertTrue(MSCReceiver.Status.failed(.portInUse(6004)).canRetry)
        XCTAssertTrue(MSCReceiver.Status.failed(.system("")).canRetry)
        XCTAssertFalse(MSCReceiver.Status.failed(.invalidPort).canRetry)
        XCTAssertFalse(MSCReceiver.Status.listening(port: 6004).canRetry)
        XCTAssertFalse(MSCReceiver.Status.off.canRetry)
    }

    func test_changingThePort_movesTheReceiver() async throws {
        let first = try LoopbackUDP.freePort()
        let second = try LoopbackUDP.freePort()
        let console = try LoopbackUDP()
        receiver.update(enabled: true, port: first)
        XCTAssertEqual(receiver.status, .listening(port: first))
        receiver.update(enabled: true, port: second)
        XCTAssertEqual(receiver.status, .listening(port: second))
        console.send(go(2), to: second)
        try await wait(until: cues() == [2], "a message on the new port")
        try await waitUntilFree(first)
    }

    func test_disabling_closesTheSocket() async throws {
        let port = try LoopbackUDP.freePort()
        receiver.update(enabled: true, port: port)
        XCTAssertThrowsError(try LoopbackUDP(port: port), "the port should be taken while receiving")
        receiver.update(enabled: false, port: port)
        XCTAssertEqual(receiver.status, .off)
        try await waitUntilFree(port)
    }

    private func waitUntilFree(_ port: Int) async throws {
        try await wait(until: (try? LoopbackUDP(port: port)) != nil, "port \(port) to be released")
    }

    func test_storedSettings_defaultToOff() throws {
        let name = "MSCReceiverTests"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        defer { defaults.removePersistentDomain(forName: name) }
        receiver.applyStoredSettings(defaults)
        XCTAssertEqual(receiver.status, .off)

        let port = try LoopbackUDP.freePort()
        defaults.set(true, forKey: MSCReceiverSettings.enabledKey)
        defaults.set(port, forKey: MSCReceiverSettings.portKey)
        receiver.applyStoredSettings(defaults)
        XCTAssertEqual(receiver.status, .listening(port: port))
    }

    // MARK: - Errors

    func test_portHeldByAnotherApp_isReported_andRetryWorks() throws {
        var other: LoopbackUDP? = try LoopbackUDP()
        let port = try XCTUnwrap(other?.port)
        receiver.update(enabled: true, port: port)
        XCTAssertEqual(receiver.status, .failed(.portInUse(port)))
        other = nil
        receiver.update(enabled: true, port: port)
        XCTAssertEqual(receiver.status, .listening(port: port))
    }

    func test_portOutOfRange_isReported() {
        for port in [-1, 0, 65_536, 1_000_000] {
            receiver.update(enabled: true, port: port)
            XCTAssertEqual(receiver.status, .failed(.invalidPort), "\(port)")
        }
    }

    /// Two copies of OnlyCue, or OnlyCue beside another MSC tool that shares.
    func test_twoReceivers_canShareThePort() throws {
        let port = try LoopbackUDP.freePort()
        let second = MSCReceiver(bindAddress: INADDR_LOOPBACK)
        receiver.update(enabled: true, port: port)
        second.update(enabled: true, port: port)
        XCTAssertEqual(second.status, .listening(port: port))
        second.update(enabled: false, port: port)
    }

    // MARK: - Monitor columns

    private func entry(_ message: MSCMessage, at date: Date = .now) -> MSCMonitorEntry {
        MSCMonitorEntry(id: 0, date: date, sender: "2.0.0.193", message: message)
    }

    func test_go_showsTheCueAndPageDotExec() {
        let item = entry(.go(cueThousandths: 12_500, executor: MSCExecutor(page: 108, number: 1)))
        XCTAssertEqual([item.commandText, item.cueText, item.executorText], ["Go", "Cue 12.5", "Exec 108.1"])
        XCTAssertEqual(entry(.go(cueThousandths: 13_000, executor: nil)).cueText, "Cue 13")
        XCTAssertEqual(entry(.go(cueThousandths: 1_005, executor: nil)).cueText, "Cue 1.005")
        XCTAssertFalse(entry(.go(cueThousandths: 1_000, executor: nil)).executorText.isEmpty)
    }

    func test_otherCommands_showOnlyTheirName() {
        let names = [0x02: "Stop", 0x06: "Set", 0x0A: "Off", 0x20: "Command 20"] as [UInt8: String]
        for (command, name) in names {
            let item = entry(.other(command: command))
            XCTAssertEqual([item.commandText, item.cueText, item.executorText], [name, "", ""])
        }
    }

    func test_time_hasMilliseconds() throws {
        let parts = DateComponents(year: 2026, month: 12, day: 26, hour: 21, minute: 4, second: 9)
        let date = try XCTUnwrap(Calendar.current.date(from: parts))
        XCTAssertEqual(entry(.other(command: 2), at: date.addingTimeInterval(0.140)).timeText, "21:04:09.140")
    }
}
