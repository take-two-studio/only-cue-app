import Foundation

/// A grandMA2 executor. The console sends `exec.page`; everywhere in OnlyCue
/// reads `page.exec`, so the fields are named rather than ordered.
struct MSCExecutor: Equatable {
    let page: Int
    let number: Int
}

/// A MIDI Show Control message from grandMA2, reduced to what Follow MA2 needs.
enum MSCMessage: Equatable {
    /// Go or Timed_Go. The cue is in thousandths (`12.500` → 12500), so matching
    /// never compares doubles. `executor` is nil when the console is set to send
    /// none (`Default Only`).
    case go(cueThousandths: Int, executor: MSCExecutor?)
    /// Any other command (Stop, Set, …), by its command byte.
    case other(command: UInt8)
}
