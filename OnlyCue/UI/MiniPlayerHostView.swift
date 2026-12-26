import SwiftUI

/// The reactive content hosted inside the Mini Player panel. Derives a fresh
/// `MiniPlayerModel` from the shared engine + document + context on every change
/// and wires the transport buttons to the same seek/play seams the main window
/// uses (`MediaItem.cue(steppingFrom:)`, `showGoDecision`). Reads only reference
/// / observable state so it stays live for the panel's whole lifetime.
struct MiniPlayerHostView: View {

    let engine: PlayerEngine
    @ObservedObject var document: CueListDocument
    // See `DocumentView` — keeps the mini player's rate interlock reactive to
    // both timecode outputs rather than only to LTC.
    @ObservedObject private var ltcRoutingStore = LTCRoutingStore.shared
    @ObservedObject private var mtcOutputStore = MTCOutputStore.shared
    let context: MiniPlayerContext
    /// Shared seek-task box — owned by `DocumentView` so the key monitor and
    /// the host buttons use one `SeekTaskBox`, preventing overlapping seeks (#743).
    let seekBox: SeekTaskBox
    /// Steps to another song and plays it, as the main window does (#753).
    let onStepSong: (MediaItem.PlayheadStep) -> Void

    var body: some View {
        let actions = MiniPlaybackActions(
            engine: engine,
            document: document,
            context: context,
            timecodeOutputEnabled: TimecodeOutputInterlock.isEngagedNow,
            seekTaskBox: seekBox
        )
        let model = MiniPlayerModel.make(
            currentTime: engine.currentTime,
            duration: engine.duration,
            item: document.model.activeItem,
            timecodeSettings: document.model.timecodeSettings,
            cuePointTypes: document.model.cuePointTypes,
            editorMode: context.editorMode,
            showGoTypeID: context.showGoTypeID
        )
        MiniPlayerView(
            model: model,
            isPlaying: engine.isPlayingOrStarting,
            onPlayPause: { actions.playPause() },
            onPrevCue: { actions.stepCue(.previous) },
            onNextCue: { actions.stepCue(.next) },
            onPrevSong: { onStepSong(.previous) },
            onNextSong: { onStepSong(.next) },
            onGo: { actions.go() },
            onSeek: { actions.seek(toFraction: $0) },
            canPrevSong: CueCommands.canStepSong(.previous, activeID: document.model.activeItemID, in: document.model.items),
            canNextSong: CueCommands.canStepSong(.next, activeID: document.model.activeItemID, in: document.model.items),
            canPrevCue: hasCue(.previous),
            canNextCue: hasCue(.next)
        )
    }

    /// Whether a prev / next cue exists relative to the playhead (#753) — mirrors
    /// `MiniPlaybackActions.stepCue`'s walk so the button disables exactly when the seek would no-op.
    private func hasCue(_ direction: MediaItem.PlayheadStep) -> Bool {
        document.model.activeItem?.cue(
            steppingFrom: engine.currentTime,
            direction: direction,
            typeID: context.showGoTypeID
        ) != nil
    }
}
