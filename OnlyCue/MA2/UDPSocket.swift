import Foundation

/// The few BSD socket calls `MSCReceiver` needs.
enum UDPSocket {

    /// Opens a non-blocking IPv4 socket. The port is shared, so another MSC tool
    /// can listen beside OnlyCue if it shares too; one that does not gives
    /// `EADDRINUSE`.
    static func open(address: in_addr_t, port: UInt16) throws(POSIXError) -> Int32 {
        let descriptor = socket(AF_INET, SOCK_DGRAM, 0)
        guard descriptor >= 0 else { throw lastError() }

        var on: Int32 = 1
        let size = socklen_t(MemoryLayout<Int32>.size)
        var endpoint = sockaddr_in()
        endpoint.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        endpoint.sin_family = sa_family_t(AF_INET)
        endpoint.sin_port = port.bigEndian
        endpoint.sin_addr.s_addr = address.bigEndian

        let isReady = setsockopt(descriptor, SOL_SOCKET, SO_REUSEADDR, &on, size) == 0
            && setsockopt(descriptor, SOL_SOCKET, SO_REUSEPORT, &on, size) == 0
            && fcntl(descriptor, F_SETFL, O_NONBLOCK) == 0
            && fcntl(descriptor, F_SETFD, FD_CLOEXEC) == 0
            && withUnsafePointer(to: &endpoint) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    bind(descriptor, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            } == 0
        guard isReady else {
            let error = lastError()
            close(descriptor)
            throw error
        }
        return descriptor
    }

    /// The next datagram and its sender's IP address, or nil if none is waiting.
    static func receive(from descriptor: Int32) throws(POSIXError) -> (data: Data, sender: String)? {
        var buffer = [UInt8](repeating: 0, count: 2048)
        var sender = sockaddr_in()
        var size = socklen_t(MemoryLayout<sockaddr_in>.size)
        let count = withUnsafeMutablePointer(to: &sender) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                recvfrom(descriptor, &buffer, buffer.count, 0, $0, &size)
            }
        }
        guard count >= 0 else {
            let error = lastError()
            if [.EAGAIN, .EINTR].contains(error.code) { return nil }
            throw error
        }
        return (Data(buffer.prefix(count)), String(cString: inet_ntoa(sender.sin_addr)))
    }

    private static func lastError() -> POSIXError {
        POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
    }
}
