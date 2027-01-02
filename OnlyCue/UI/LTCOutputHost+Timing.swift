import AVFoundation
import SwiftUI

/// When LTC starts, and how it finds the song again after a jump (#970, #985).
extension LTCOutputHost {

    /// Whether the song's sound goes through the tap, which then says when LTC starts.
    private var hearsMusic: Bool {
        programTap != nil && engine.loadedItem.flatMap(ProgramAudioTap.loadedTrack) != nil
    }

    /// The player has moved during playback. LTC goes on until the song is heard from there.
    func jumped() {
        guard engine.isPlaying, output.isRunning else { return }
        guard hearsMusic else { return followPlayer() }
        // The tap reports the first sound. Should it not, LTC starts again.
        let id = UUID()
        jumpID = id
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(1_500))
            if id == jumpID { start(playing: engine.isPlaying) }
        }
    }

    /// What a tap calls with its first sound, and with the first one after each jump. LTC
    /// does not wait forever for the start: a song may take long to load, or bring no
    /// sound at all.
    func startingLTC() -> @MainActor @Sendable (ProgramAudioTap.Start) -> Void {
        let id = UUID()
        waitID = id
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(1_500))
            if output.isWaitingForMusic { songStarted(ProgramAudioTap.Start(position: engine.currentTime, time: 0), for: id) }
        }
        return { songStarted($0, for: id) }
    }

    /// LTC starts with the player's clock, once that runs evenly.
    func followPlayer() {
        let id = UUID()
        waitID = id
        Task { @MainActor in
            var last: PlayerEngine.Clock?
            for _ in 0..<150 {
                guard id == waitID else { return }
                let clock = engine.clock
                if let clock, let last, clock.isContinuation(of: last) {
                    return songStarted(ProgramAudioTap.Start(position: clock.position + 0.05, time: clock.hostTime + 0.05), for: id)
                }
                last = clock
                try? await Task.sleep(for: .milliseconds(10))
            }
            songStarted(ProgramAudioTap.Start(position: engine.currentTime, time: 0), for: id)
        }
    }

    /// LTC starts with the first whole frame in the song from here. If it already runs
    /// with the song, it stays as it is: each move is a dropout at the console.
    func songStarted(_ start: ProgramAudioTap.Start, for id: UUID) {
        guard id == waitID, output.isRunning, let item = clip else { return }
        jumpID = nil
        if let ltcClock {
            let due = ltcClock.hostTime + start.position - ltcClock.position
            let early = due - start.time
            if hearsMusic ? (-0.02...0.15).contains(early) : abs(early) < 0.01 { return output.playMusic(at: due) }
        }
        let first = timecodeSettings.firstFrame(fromPlaybackSeconds: start.position, forItem: item)
        // Later than planned if the main thread was busy.
        let now = AVAudioTime.seconds(forHostTime: mach_absolute_time())
        let time = max(start.time, now + 0.03)
        // Without music to delay, LTC takes the next frame instead of starting late.
        let ltcTime = time + first.seconds - start.position
        output.begin(at: first.timecode, ltcTime: ltcTime, musicTime: time)
        ltcClock = PlayerEngine.Clock(position: first.seconds, hostTime: ltcTime)
        engine.timecodeStart = .at(position: first.seconds, hostTime: ltcTime)
    }
}
