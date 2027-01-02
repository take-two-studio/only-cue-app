import Foundation

/// Finds the first sound of the music in what the player hands to a `ProgramAudioTap`,
/// and its position in the song, so that LTC can start with it (#970): when the tap is
/// new, and again after each jump (#985).
///
/// A new tap first gets sound that may be left from before, then a block without a
/// position. After a jump during playback, a silent block with the position jumped to
/// comes in its place. The next block is labelled a little earlier than the target, and
/// from there on the music is late by `latency`: that much silence comes first, and after
/// it the sound at a block's position is `latency` ahead of it.
/// Apple does not document this. It was measured with WAV and AAC from 22.05 to 192 kHz,
/// from the start of a song, after a pause and after a seek, and with WAV at 44.1 and
/// 48 kHz for jumps during playback.
struct ProgramAudioStart {

    private let sampleRate: Double
    /// Of the player's pitch algorithm (`PlayerEngine` uses `.spectral`), in frames.
    private let latency: Int
    private var silenceLeft: Int?
    /// How long the music has been looked for, in frames.
    private var framesSought = 0
    /// Where the next block begins if the song just goes on.
    private var expected: TimeInterval?
    /// Where the last jump went. `nil` after a block without a position.
    private var target: TimeInterval?
    /// For how many more frames jumps are ignored, after the positions made no sense.
    private var framesIgnored = 0
    /// Whether the sound that comes now belongs to the music since the last start or jump.
    private(set) var isFound = false

    init(sampleRate: Double) {
        self.sampleRate = sampleRate
        latency = sampleRate < 40_000 ? 2_048 : sampleRate < 80_000 ? 4_096 : 8_192
    }

    /// Takes the next block. Returns the frame in it where the music begins and the song
    /// position there, or `nil` if it does not begin in this block.
    mutating func find(position: TimeInterval, frames: Int) -> (frame: Int, position: TimeInterval)? {
        defer { expected = position.isFinite ? position + Double(frames) / sampleRate : nil }
        let isLeadIn = look(at: position, frames: frames)
        guard !isFound else { return nil }
        let sought = framesSought
        framesSought += frames
        guard position.isFinite else { return nil }
        // Nothing for a whole second: take what there is. Sound that may be out of step is
        // better than none.
        if sought >= Int(sampleRate) {
            framesIgnored = 10 * Int(sampleRate)
            return found(at: 0, position: position)
        }
        guard isLeadIn, let silence = silenceLeft else { return nil }
        guard silence < frames else {
            silenceLeft = silence - frames
            return nil
        }
        return found(at: silence, position: position)
    }

    private mutating func found(at frame: Int, position: TimeInterval) -> (frame: Int, position: TimeInterval) {
        isFound = true
        target = nil
        framesSought = 0
        return (frame, position + Double(frame + latency) / sampleRate)
    }

    /// Whether the block leads up to the music, after noting a start or a jump.
    private mutating func look(at position: TimeInterval, frames: Int) -> Bool {
        guard position.isFinite else {
            lose(target: nil)
            return false
        }
        guard let expected, abs(position - expected) > 0.005 else {
            framesIgnored = max(0, framesIgnored - frames)
            return true
        }
        let isSeek = abs(position - expected) > 0.1
        guard isSeek || framesIgnored == 0 else {
            framesIgnored = 10 * Int(sampleRate)
            return true
        }
        let leadsUp = target.map { position < $0 && position > $0 - 2 * Double(latency) / sampleRate } ?? false
        lose(target: leadsUp ? target : position)
        // One seek after another is no sign of positions that make no sense.
        if isSeek, !leadsUp { framesSought = 0 }
        if isSeek { framesIgnored = 0 }
        return leadsUp
    }

    private mutating func lose(target: TimeInterval?) {
        if isFound { framesSought = 0 }
        isFound = false
        self.target = target
        silenceLeft = latency
    }
}
