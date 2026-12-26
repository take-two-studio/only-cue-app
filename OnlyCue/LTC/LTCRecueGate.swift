import Foundation

/// Whether a playhead move means the LTC generator has to start over at the new
/// position. Re-cueing is a short dropout at the console, so ordinary ticks and
/// short seeks leave it running.
enum LTCRecueGate {

    /// Seconds. Normal playback advances about 0.1 s per tick.
    private static let seekThreshold: TimeInterval = 1

    /// - Parameter isJump: the move was a jump from the console (#898). Those may
    ///   be shorter, and the console depends on the timecode that follows.
    static func needsRecue(from old: TimeInterval, to new: TimeInterval, isJump: Bool) -> Bool {
        isJump || abs(new - old) > seekThreshold
    }
}
