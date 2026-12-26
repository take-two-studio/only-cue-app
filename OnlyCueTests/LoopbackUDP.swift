import Foundation
import XCTest

/// A plain UDP socket on 127.0.0.1, standing in for the console or for another
/// app that holds a port. Loopback only, so macOS never shows a firewall prompt.
final class LoopbackUDP {
    let port: Int
    private let descriptor: Int32

    /// Binds without address reuse, like an app that wants the port to itself.
    /// Port 0 picks a free one.
    init(port: Int = 0) throws {
        let descriptor = socket(AF_INET, SOCK_DGRAM, 0)
        var address = Self.address(port: port)
        let bound = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(descriptor, $0, Self.length) }
        }
        guard descriptor >= 0, bound == 0 else {
            let code = POSIXErrorCode(rawValue: errno) ?? .EIO
            if descriptor >= 0 { close(descriptor) }
            throw POSIXError(code)
        }
        var actual = sockaddr_in()
        var size = Self.length
        _ = withUnsafeMutablePointer(to: &actual) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { getsockname(descriptor, $0, &size) }
        }
        self.descriptor = descriptor
        self.port = Int(UInt16(bigEndian: actual.sin_port))
    }

    deinit { close(descriptor) }

    /// A port that was free a moment ago.
    static func freePort() throws -> Int { try LoopbackUDP().port }

    func send(_ data: Data, to port: Int) {
        var address = Self.address(port: port)
        let sent = data.withUnsafeBytes { bytes in
            withUnsafePointer(to: &address) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    sendto(descriptor, bytes.baseAddress, bytes.count, 0, $0, Self.length)
                }
            }
        }
        XCTAssertEqual(sent, data.count, "send failed: \(String(cString: strerror(errno)))")
    }

    private static let length = socklen_t(MemoryLayout<sockaddr_in>.size)

    private static func address(port: Int) -> sockaddr_in {
        var address = sockaddr_in()
        address.sin_len = UInt8(length)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        address.sin_addr.s_addr = INADDR_LOOPBACK.bigEndian
        return address
    }
}
