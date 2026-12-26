import Foundation

/// Decodes grandMA2's MSC over Ethernet: `GMA\0MSC\0`, a 4-byte length, then a
/// MIDI Show Control SysEx. Returns nil for anything malformed or foreign — the
/// input is untrusted broadcast traffic, so it must never trap.
///
/// The length field is not checked: the manual's own examples are one byte off,
/// and the SysEx carries its own end marker.
enum MSCParser {

    private static let header: [UInt8] = [0x47, 0x4D, 0x41, 0, 0x4D, 0x53, 0x43, 0]
    private static let sysExStart = header.count + 4

    static func parse(_ data: Data) -> MSCMessage? {
        let bytes = [UInt8](data)
        guard bytes.starts(with: header), bytes.count > sysExStart,
              let end = bytes[sysExStart...].firstIndex(of: 0xF7) else { return nil }
        // F0 7F <device> 02 <format> <command> <data…>. Any device and format.
        let sysEx = Array(bytes[sysExStart..<end])
        guard sysEx.count >= 6, sysEx[0] == 0xF0, sysEx[1] == 0x7F, sysEx[3] == 0x02 else { return nil }
        let body = sysEx[6...]
        switch sysEx[5] {
        case 0x01: return go(body)
        case 0x04: return go(body.dropFirst(5))  // Timed_Go: five fade-time bytes first
        case let command: return .other(command: command)
        }
    }

    /// `<cue>`, then optionally the executor as `<exec>.<page>` or as `<exec>`
    /// and `<page>`, all separated by NUL.
    private static func go(_ body: ArraySlice<UInt8>) -> MSCMessage? {
        let fields = body.split(separator: 0, omittingEmptySubsequences: false)
        guard let cueText = fields.first, let cue = thousandths(cueText) else { return nil }
        let rest = fields.dropFirst()
        guard !rest.isEmpty else { return .go(cueThousandths: cue, executor: nil) }

        let parts = rest.count == 1 ? rest.flatMap { split($0) } : Array(rest)
        let numbers = parts.compactMap { integer($0) }
        guard numbers.count == parts.count, parts.count <= 2, numbers.allSatisfy({ $0 >= 1 }) else { return nil }
        guard numbers.count == 2 else { return .go(cueThousandths: cue, executor: nil) }
        return .go(cueThousandths: cue, executor: MSCExecutor(page: numbers[1], number: numbers[0]))
    }

    /// `12` or `12.5` → thousandths. One to three decimals.
    private static func thousandths(_ text: ArraySlice<UInt8>) -> Int? {
        let parts = split(text)
        guard parts.count <= 2, let whole = integer(parts[0]) else { return nil }
        guard parts.count == 2 else { return whole * 1000 }
        guard parts[1].count <= 3, let fraction = integer(parts[1]) else { return nil }
        let scale = [100, 10, 1][parts[1].count - 1]
        return whole * 1000 + fraction * scale
    }

    private static func split(_ text: ArraySlice<UInt8>) -> [ArraySlice<UInt8>] {
        text.split(separator: 0x2E, omittingEmptySubsequences: false)
    }

    /// One to four ASCII digits: grandMA2 numbers stop at 9999.
    private static func integer(_ text: ArraySlice<UInt8>) -> Int? {
        guard (1...4).contains(text.count), text.allSatisfy({ (0x30...0x39).contains($0) }) else { return nil }
        return text.reduce(0) { $0 * 10 + Int($1 - 0x30) }
    }
}
