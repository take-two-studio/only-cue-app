import Foundation
import os

/// Lock-protected single-producer / single-consumer FIFO of interleaved stereo
/// float samples (`L, R, L, R, …`). Hands the media's program audio from the
/// realtime `MTAudioProcessingTap` callback (`ProgramAudioTap`) to the render
/// callback of `LTCAudioOutput`'s device, which drains it. Fixed capacity in frames; an overflowing
/// `push` drops the oldest frames (glitch the past, never block the tap), an
/// underrunning `drain` zero-fills the tail. A "frame" is one `(L, R)` pair —
/// two samples.
///
/// Not `@MainActor` — both ends run on audio threads. Pure logic, unit-tested.
final class ProgramAudioRingBuffer: @unchecked Sendable {

    private let capacityFrames: Int
    /// Silence played before the first frame, and again after running dry. The tap
    /// delivers thousands of frames at a time, just as the last ones are used up, on
    /// the player's clock; the reserve covers the difference to the device's (#967).
    private let reserveFrames: Int
    private var reserveLeft: Int
    private var storage: [Float]          // capacityFrames * 2 samples
    private var head = 0                  // index (in frames) of the next frame to read
    private var count = 0                 // frames currently buffered
    /// Nothing is handed out before this moment: `.infinity` while held (#970).
    private var startsAt: TimeInterval?
    private let lock = OSAllocatedUnfairLock()

    init(capacityFrames: Int, reserveFrames: Int = 0) {
        let cap = max(1, capacityFrames)
        self.capacityFrames = cap
        self.reserveFrames = reserveFrames
        reserveLeft = reserveFrames
        storage = [Float](repeating: 0, count: cap * 2)
    }

    /// Append interleaved stereo samples. A non-even-length input is rejected
    /// wholesale (it can't be split into frames). Keeps at most the newest
    /// `capacityFrames` frames of the combined buffer.
    func push(interleavedStereo samples: [Float]) {
        guard !samples.isEmpty, samples.count.isMultiple(of: 2) else { return }
        let incomingFrames = samples.count / 2
        lock.withLock {
            // Only the last `capacityFrames` of the incoming frames can survive.
            let keepFrames = min(incomingFrames, capacityFrames)
            let srcFrameStart = incomingFrames - keepFrames

            // Make room: if buffering `keepFrames` more would exceed capacity,
            // drop that many of the oldest already-buffered frames.
            let overflow = (count + keepFrames) - capacityFrames
            if overflow > 0 {
                head = (head + overflow) % capacityFrames
                count -= overflow
            }

            let writeStart = (head + count) % capacityFrames
            for offset in 0..<keepFrames {
                let dstFrame = (writeStart + offset) % capacityFrames
                let src = (srcFrameStart + offset) * 2
                storage[dstFrame * 2] = samples[src]
                storage[dstFrame * 2 + 1] = samples[src + 1]
            }
            count += keepFrames
        }
    }

    /// Hands out exactly `frameCount` frames, oldest first, as frame number, left and
    /// right; silence once nothing is buffered. Allocates nothing, because the audio
    /// thread calls it. `time` is when the first of them is heard.
    func drain(
        frameCount: Int, at time: TimeInterval = 0, sampleRate: Double = 48_000, _ deliver: (Int, Float, Float) -> Void
    ) {
        guard frameCount > 0 else { return }
        lock.withLock {
            var heldBack = count >= 1 ? min(reserveLeft, frameCount) : 0
            if let startsAt {
                let wait = max(0, (startsAt - time) * sampleRate).rounded()
                guard wait < Double(frameCount) else {
                    for frame in 0..<frameCount { deliver(frame, 0, 0) }
                    return
                }
                self.startsAt = nil
                // The time between `release` and the start is the reserve.
                reserveLeft = 0
                heldBack = Int(wait)
            }
            reserveLeft = max(0, reserveLeft - heldBack)
            let take = min(frameCount - heldBack, count)
            if heldBack + take < frameCount { reserveLeft = reserveFrames }
            for frame in 0..<heldBack { deliver(frame, 0, 0) }
            for offset in 0..<take {
                let srcFrame = (head + offset) % capacityFrames
                deliver(heldBack + offset, storage[srcFrame * 2], storage[srcFrame * 2 + 1])
            }
            for frame in (heldBack + take)..<frameCount { deliver(frame, 0, 0) }
            head = (head + take) % capacityFrames
            count -= take
        }
    }

    /// Keeps back what is pushed from now on, until the moment given to `release`.
    func hold() {
        lock.withLock { startsAt = .infinity }
    }

    /// `time` is on the clock of `drain`; `nil` hands out at once.
    func release(at time: TimeInterval?) {
        lock.withLock { startsAt = time }
    }

    func flush() {
        lock.withLock {
            head = 0
            count = 0
            reserveLeft = reserveFrames
        }
    }
}
