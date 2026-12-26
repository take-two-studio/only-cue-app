import Foundation

/// Assembles MSC-over-Ethernet datagrams byte by byte, so fixtures state the
/// wire format independently of `MSCParser` (#896).
enum MSCPack {
    static let header: [UInt8] = Array("GMA".utf8) + [0] + Array("MSC".utf8) + [0]

    /// `declaredLength` defaults to the real datagram length, as onPC sends it.
    static func datagram(sysEx: [UInt8], declaredLength: Int? = nil) -> Data {
        let length = UInt32(declaredLength ?? header.count + 4 + sysEx.count)
        let lengthBytes = (0..<4).map { UInt8(truncatingIfNeeded: length >> (8 * $0)) }
        return Data(header + lengthBytes + sysEx)
    }

    static func sysEx(device: UInt8 = 0x7F, format: UInt8 = 0x7F, command: UInt8, _ data: [UInt8]) -> [UInt8] {
        [0xF0, 0x7F, device, 0x02, format, command] + data + [0xF7]
    }

    static func command(_ command: UInt8, _ data: [UInt8]) -> Data {
        datagram(sysEx: sysEx(command: command, data))
    }

    /// Text fields separated by NUL: the cue, then the executor field(s).
    static func fields(_ fields: String...) -> [UInt8] {
        Array(fields.map { Array($0.utf8) }.joined(separator: [0]))
    }

    static func hex(_ text: String) -> Data {
        Data(text.split(separator: " ").compactMap { UInt8($0, radix: 16) })
    }
}

/// Datagrams captured from grandMA2 onPC 3.9.60.50 on 2026-12-26.
enum MSCCapture {
    static let goCue6 = MSCPack.hex(
        "47 4d 41 00 4d 53 43 00 1e 00 00 00 f0 7f 7f 02 7f 01 36 2e 30 30 30 00 31 2e 31 30 38 f7"
    )
    static let goCue12Point5 = MSCPack.hex(
        "47 4d 41 00 4d 53 43 00 1f 00 00 00 f0 7f 7f 02 7f 01 31 32 2e 35 30 30 00 31 2e 31 30 38 f7"
    )
    static let pause = MSCPack.hex(
        "47 4d 41 00 4d 53 43 00 1e 00 00 00 f0 7f 7f 02 7f 02 30 2e 30 30 30 00 31 2e 31 30 38 f7"
    )
    static let set = MSCPack.hex("47 4d 41 00 4d 53 43 00 17 00 00 00 f0 7f 7f 02 7f 06 00 6c 7f 7f f7")
    static let off = MSCPack.hex(
        "47 4d 41 00 4d 53 43 00 1e 00 00 00 f0 7f 7f 02 7f 0a 30 2e 30 30 30 00 31 2e 31 30 38 f7"
    )
}
