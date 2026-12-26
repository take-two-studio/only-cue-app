import Foundation

/// Whether a playhead move means the LTC generator has to start over at the new
/// position. Re-cueing is a short dropout at the console, so ordinary ticks and
/// short seeks leave it running.
struct LTCRecueGate {

    /// Seconds. Normal playback advances about 0.1 s per tick.
    private static let seekThreshold: TimeInterval = 1

    /// `PlayerEngine.jumpCount` as far as the generator's position includes it.
    private var seenJumps = 0

    /// The generator started at the current position, wherever a jump put it.
    mutating func started(jumpCount: Int) {
        seenJumps = jumpCount
    }

    /// A jump from the console (#898) counts however short it is, as the console
    /// depends on the timecode that follows.
    mutating func needsRecue(from old: TimeInterval, to new: TimeInterval, jumpCount: Int) -> Bool {
        let isJump = jumpCount != seenJumps
        seenJumps = jumpCount
        return isJump || abs(new - old) > Self.seekThreshold
    }
}
