import AVFoundation
import SwiftUI

/// When LTC starts, and how it finds the song again after a jump (#970, #985).
extension LTCOutputHost {

    /// Whether the song's sound goes through the tap, which then says when LTC starts.
    private var hearsMusic: Bool {
        programTap != nil && engine.loadedItem.flatMap(ProgramAudioTap.loadedTrack) != nil
    }

    /// The player has moved during playback. LTC goes on until the song is heard from there.
    func jumped(since began: TimeInterval, seek number: Int) {
        guard engine.isPlaying, output.isRunning else { return }
        let target = engine.currentTime
        guard hearsMusic, hasSound(at: target) else { return followPlayer() }
        // The tap reports the first sound, perhaps already. Should it not, LTC goes by the
        // player.
        let wait = waitID
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(1_500))
            guard wait == waitID, number == engine.seeksBegun else { return }
            // Just as a jump begins, the sound of the one before it may still be reported.
            let isHeard = lastSound.hostTime >= began && abs(lastSound.position - target) < 0.5
            if !isHeard { followPlayer() }
        }
    }

    /// The sound of a video can end before its picture.
    private func hasSound(at seconds: TimeInterval) -> Bool {
        guard let track = engine.loadedItem.flatMap(ProgramAudioTap.loadedTrack),
              case .loaded(let range) = track.status(of: .timeRange) else { return true }
        return seconds < range.end.seconds - 0.1
    }

    /// What a tap calls with its first sound, and with the first one after each jump. LTC
    /// does not wait forever for the start: a song may take long to load, or bring no
    /// sound at all.
    func startingLTC() -> @MainActor @Sendable (ProgramAudioTap.Start) -> Void {
        let id = UUID(), began = CACurrentMediaTime()
        waitID = id
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(1_500))
            if id == waitID, lastSound.hostTime < began { followPlayer() }
        }
        return { start in
            // A late report from before a jump to where there is no sound does not count.
            guard id == waitID, hasSound(at: engine.clock?.position ?? engine.currentTime) else { return }
            followID = nil   // the music itself is what LTC has to match
            lastSound = PlayerEngine.Clock(position: start.position, hostTime: CACurrentMediaTime())
            songStarted(start, stayingWithin: -0.02...0.06)
        }
    }

    /// LTC goes by the player's clock, once that runs evenly.
    func followPlayer() {
        let id = UUID(), wait = waitID ?? UUID()
        followID = id
        waitID = wait
        Task { @MainActor in
            var last: PlayerEngine.Clock?
            for _ in 0..<150 {
                guard id == followID, wait == waitID else { return }
                let clock = engine.clock
                if let clock, let last, clock.isContinuation(of: last) {
                    return songStarted(
                        ProgramAudioTap.Start(position: clock.position + 0.05, time: clock.hostTime + 0.05),
                        stayingWithin: -0.01...0.01
                    )
                }
                last = clock
                try? await Task.sleep(for: .milliseconds(10))
            }
            guard id == followID, wait == waitID else { return }
            songStarted(ProgramAudioTap.Start(position: engine.currentTime, time: 0), stayingWithin: 0...0)
        }
    }

    /// LTC starts with the first whole frame in the song from here. If it already runs
    /// with the song, it stays as it is, because each move is a dropout at the console:
    /// the sound may then wait for LTC by as much as `tolerance`.
    private func songStarted(_ start: ProgramAudioTap.Start, stayingWithin tolerance: ClosedRange<TimeInterval>) {
        guard output.isRunning, let item = clip else { return }
        let now = CACurrentMediaTime()
        if let ltcStart, let elapsed = output.elapsed {
            let due = elapsed.hostTime + start.position - (ltcStart.position + elapsed.seconds)
            if tolerance.contains(due - start.time), due > now + 0.01 { return output.playMusic(at: due) }
        }
        let first = timecodeSettings.firstFrame(fromPlaybackSeconds: start.position, forItem: item)
        // Later than planned if the main thread was busy. The player's clock goes on then.
        let time = max(start.time, now + 0.03)
        let ltcTime = time + first.seconds - start.position
        output.begin(at: first.timecode, ltcTime: ltcTime, musicTime: time)
        ltcStart = PlayerEngine.Clock(position: first.seconds, hostTime: ltcTime)
        engine.timecodeStart = .at(position: first.seconds, hostTime: ltcTime)
    }
}
