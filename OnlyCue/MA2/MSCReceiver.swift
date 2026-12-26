import Foundation
import Observation

/// Listens for grandMA2's MSC over Ethernet. One per app, shared by every
/// window: the console broadcasts, and a broadcast reaches every socket on the
/// port, so per-document receivers (as OSC has, ADR-016) would all act on it
/// (ADR-039).
///
/// Uses a BSD socket because `NWListener` delivered only the first of five
/// datagrams the console broadcast. Reads on the main queue, one datagram per
/// event: messages stay in order, and a flood is dropped by the kernel instead
/// of piling up in the app.
@MainActor
@Observable
final class MSCReceiver {

    enum Status: Equatable {
        case off
        case listening(port: Int)
        case failed(Failure)

        /// Whether applying the same settings again could work.
        var canRetry: Bool {
            switch self {
            case .failed(.portInUse), .failed(.system): true
            case .failed(.invalidPort), .off, .listening: false
            }
        }
    }

    enum Failure: Equatable {
        case invalidPort
        case portInUse(Int)
        case system(String)
    }

    #if DEBUG
    static let shared = MSCReceiver(bindAddress: UITestMSCHandler.bindAddress)
    #else
    static let shared = MSCReceiver()
    #endif

    private static let entryLimit = 50

    private(set) var status = Status.off
    /// Newest first.
    private(set) var entries: [MSCMonitorEntry] = []

    /// Whether anything has arrived since launch, so the network lets messages in.
    var hasReceived: Bool { nextEntryID > 0 }

    /// Acts on each message and says what it did, for the monitor.
    @ObservationIgnored var onMessage: ((MSCMessage) -> MA2FollowDecision?)?

    @ObservationIgnored private let bindAddress: in_addr_t
    @ObservationIgnored private var source: DispatchSourceRead?
    @ObservationIgnored private var nextEntryID = 0

    /// Tests bind to loopback, which never triggers the firewall prompt.
    init(bindAddress: in_addr_t = INADDR_ANY) {
        self.bindAddress = bindAddress
    }

    /// Applies the settings. Calling it again after a failure retries.
    func update(enabled: Bool, port: Int) {
        guard !(enabled && status == .listening(port: port)) else { return }
        // The cancel handler closes the socket.
        source?.cancel()
        source = nil
        status = enabled ? listen(on: port) : .off
    }

    func applyStoredSettings(_ defaults: UserDefaults = .standard) {
        update(
            enabled: defaults.bool(forKey: MSCReceiverSettings.enabledKey),
            port: defaults.object(forKey: MSCReceiverSettings.portKey) as? Int ?? MSCReceiverSettings.defaultPort
        )
    }

    func clear() {
        entries.removeAll()
    }

    private func listen(on port: Int) -> Status {
        guard let udpPort = UInt16(exactly: port), udpPort > 0 else { return .failed(.invalidPort) }
        let descriptor: Int32
        do {
            descriptor = try UDPSocket.open(address: bindAddress, port: udpPort)
        } catch {
            return .failed(error.code == .EADDRINUSE ? .portInUse(port) : .system(error.localizedDescription))
        }
        let source = DispatchSource.makeReadSource(fileDescriptor: descriptor, queue: .main)
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated { self?.receive(from: descriptor) }
        }
        source.setCancelHandler { close(descriptor) }
        source.resume()
        self.source = source
        return .listening(port: port)
    }

    private func receive(from descriptor: Int32) {
        do {
            guard let (data, sender) = try UDPSocket.receive(from: descriptor),
                  let message = MSCParser.parse(data) else { return }
            let entry = MSCMonitorEntry(
                id: nextEntryID, date: .now, sender: sender, message: message, decision: onMessage?(message)
            )
            entries.insert(entry, at: 0)
            nextEntryID += 1
            if entries.count > Self.entryLimit { entries.removeLast() }
        } catch {
            // A dead socket stays readable, so keeping it would spin.
            source?.cancel()
            source = nil
            status = .failed(.system(error.localizedDescription))
        }
    }
}

/// `UserDefaults` keys for the receiver, as `OSCServerSettings` does for OSC.
enum MSCReceiverSettings {
    static let enabledKey = "mscReceiveEnabled"
    static let portKey = "mscReceivePort"
    /// grandMA2's default MSC port.
    static let defaultPort = 6004
}
