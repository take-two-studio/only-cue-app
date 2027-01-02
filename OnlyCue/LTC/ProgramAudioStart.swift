import Foundation

/// Finds the first sound of the music in what the player hands to a `ProgramAudioTap`,
/// and its position in the song, so that LTC can start with it (#970): when the tap is
/// new, and again after each jump (#985).
///
/// The player first hands out sound that may be left from before, then a block without a
/// position. From the next block on, the music is late by `latency`: that much silence
/// comes first, and after it the sound at a block's position is `latency` ahead of it.
/// Apple does not document this. It was measured with WAV and AAC from 22.05 to 192 kHz,
/// from the start of a song, after a pause and after a seek.
struct ProgramAudioStart {

    private let sampleRate: Double
    /// Of the player's pitch algorithm (`PlayerEngine` uses `.spectral`), in frames.
    private let latency: Int
    private var silenceLeft: Int?
    private var framesSeen = 0
    /// Whether the sound that comes now belongs to the music since the last start or jump.
    private(set) var isFound = false

    init(sampleRate: Double) {
        self.sampleRate = sampleRate
        latency = sampleRate < 40_000 ? 2_048 : sampleRate < 80_000 ? 4_096 : 8_192
    }

    /// Takes the next block. Returns the frame in it where the music begins and the song
    /// position there, or `nil` if the music has not begun.
    mutating func find(position: TimeInterval, frames: Int) -> (frame: Int, position: TimeInterval)? {
        defer { framesSeen += frames }
        guard position.isFinite else {
            silenceLeft = latency
            isFound = false
            return nil
        }
        guard !isFound else { return nil }
        // No block without a position for a whole second: take what there is, or LTC
        // would never start.
        if silenceLeft == nil, Double(framesSeen) >= sampleRate { silenceLeft = 0 }
        guard let silence = silenceLeft else { return nil }
        guard silence < frames else {
            silenceLeft = silence - frames
            return nil
        }
        isFound = true
        return (silence, position + Double(silence + latency) / sampleRate)
    }
}
