import Foundation
import XCTest

/// Sends MSC to the app under test as grandMA2 does (#898). Never binds: the UI
/// test runner's sandbox allows sending only.
struct ConsoleSender {

    let port: Int
    var launchArgument: String { "--ui-test-msc-port=\(port)" }

    /// Each launch gets its own port, so a slow-closing app cannot hold it.
    init() {
        port = Int.random(in: 40_000...60_000)
    }

    func go(cue: String, exec: String) {
        let fields = Array(cue.utf8) + [0] + Array(exec.utf8)
        let sysEx: [UInt8] = [0xF0, 0x7F, 0x7F, 0x02, 0x7F, 0x01] + fields + [0xF7]
        let length = UInt32(12 + sysEx.count)
        let lengthBytes = (0..<4).map { UInt8(truncatingIfNeeded: length >> (8 * $0)) }
        send(Array("GMA".utf8) + [0] + Array("MSC".utf8) + [0] + lengthBytes + sysEx)
    }

    private func send(_ bytes: [UInt8]) {
        let descriptor = socket(AF_INET, SOCK_DGRAM, 0)
        defer { close(descriptor) }
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        address.sin_addr.s_addr = INADDR_LOOPBACK.bigEndian
        let sent = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                sendto(descriptor, bytes, bytes.count, 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        XCTAssertEqual(sent, bytes.count, "send failed: \(String(cString: strerror(errno)))")
    }
}
