import Foundation

struct MSCMonitorEntry: Identifiable, Equatable {
    let id: Int
    let date: Date
    let sender: String
    let message: MSCMessage

    var timeText: String { "" }
    var commandText: String { "" }
    var cueText: String { "" }
    var executorText: String { "" }
}
