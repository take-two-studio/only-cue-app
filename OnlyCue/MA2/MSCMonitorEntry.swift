import Foundation

/// One received message, as the MSC monitor lists it.
struct MSCMonitorEntry: Identifiable, Equatable {
    let id: Int
    let date: Date
    /// The console's IP address.
    let sender: String
    let message: MSCMessage

    var timeText: String { Self.timeFormatter.string(from: date) }

    var commandText: String {
        switch message {
        case .go: "Go"
        case .other(let command): Self.commandNames[command] ?? "Command \(String(command, radix: 16, uppercase: true))"
        }
    }

    var cueText: String {
        guard case .go(let thousandths, _) = message else { return "" }
        return "Cue \(MA2CueNumber.commandString(from: Double(thousandths) / 1000))"
    }

    /// `page.exec`, as OnlyCue shows executors everywhere else.
    var executorText: String {
        guard case .go(_, let executor) = message else { return "" }
        guard let executor else { return String(localized: "No Executor") }
        return "Exec \(executor.page).\(executor.number)"
    }

    /// MSC names, except `0A`: the standard calls it Reset, but grandMA2 sends it for Off.
    private static let commandNames: [UInt8: String] = [
        0x02: "Stop",
        0x03: "Resume",
        0x05: "Load",
        0x06: "Set",
        0x07: "Fire",
        0x08: "All Off",
        0x09: "Restore",
        0x0A: "Off",
        0x0B: "Go Off"
    ]

    private static let timeFormatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "HH:mm:ss.SSS"
        return formatter
    }()
}
