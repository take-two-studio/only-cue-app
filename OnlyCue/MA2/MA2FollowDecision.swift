import Foundation

/// What a console message does to OnlyCue (Follow MA2, #896). Pure, so the rules
/// are pinned by `golden/ma2-msc-v1.json` and shared with the Windows app.
enum MA2FollowDecision: Equatable {
    case seekAndPlay(itemID: MediaItem.ID, time: TimeInterval)
    case ignore(IgnoreReason)

    enum IgnoreReason: String, Equatable, CaseIterable {
        case notGo
        /// The console's MSC Out `Exec` setting sends no page and executor.
        case noExecutor
        case noSong
        /// Several songs share the executor and none of them is active.
        case ambiguousSong
        case noCue
        /// The console reporting a cue that OnlyCue's own timecode fired.
        case echo
    }

    struct Context {
        var items: [MediaItem]
        /// While a song load or seek is in progress, pass its target here and in
        /// `position`: the player still reports where it was before.
        var activeItemID: MediaItem.ID?
        var isPlaying: Bool
        var position: TimeInterval
        var framerate: SMPTEFramerate
    }

    /// Seconds, inclusive. The console answered within 0.07 s on the test rig.
    static let echoWindow: TimeInterval = 0.5

    static func decide(_ message: MSCMessage, in context: Context) -> Self {
        guard case .go(let cueThousandths, let executor) = message else { return .ignore(.notGo) }
        guard let executor else { return .ignore(.noExecutor) }

        let songs = context.items.filter { item in
            guard let target = item.ma2PushTarget?.executor else { return false }
            return target.page == executor.page && target.number == executor.number
        }
        guard let first = songs.first else { return .ignore(.noSong) }
        let active = context.items.first { $0.id == context.activeItemID }
        guard let song = songs.count == 1 ? first : songs.first(where: { $0.id == active?.id }) else {
            return .ignore(.ambiguousSong)
        }

        guard let cue = song.cues.first(where: { matches($0, cueThousandths) }) else { return .ignore(.noCue) }

        // Compared as timecode, not position: songs whose timecodes overlap all
        // fire on the console, and another song's echo must not switch to it.
        if context.isPlaying, let active {
            let now = timecodeSeconds(at: context.position, in: active, framerate: context.framerate)
            let target = timecodeSeconds(at: cue.time, in: song, framerate: context.framerate)
            if abs(target - now) <= echoWindow { return .ignore(.echo) }
        }
        return .seekAndPlay(itemID: song.id, time: cue.time)
    }

    private static func matches(_ cue: Cue, _ thousandths: Int) -> Bool {
        // Out-of-domain numbers render as 0, the same as an unnumbered cue.
        guard thousandths > 0, let number = cue.cueNumber else { return false }
        let parts = MA2CueNumber.components(from: number)
        return parts.number * 1000 + parts.subNumber == thousandths
    }

    private static func timecodeSeconds(at time: TimeInterval, in item: MediaItem, framerate: SMPTEFramerate) -> Double {
        Double(item.startTimecodeFrames) / Double(framerate.framesPerSecond) + time
    }
}
