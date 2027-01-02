import AVFoundation
import SwiftUI

/// Drives an `MTCOutput` from the document window's transport: starts MIDI
/// Timecode on play (at the playhead's timecode, per `ProjectModel.timecodeSettings`
/// and `MTCOutputStore`), stops on pause, re-anchors on a seek, and locates the
/// receiver when the playhead moves while paused. A no-op unless MTC is enabled
/// and a destination is selected (`MTCOutputSettings.isComplete`).
///
/// The MTC twin of `LTCOutputHost`, and deliberately much smaller: there are no
/// audio taps, no channel roles and no program audio to re-route — a MIDI
/// destination has no channels, so the destination *is* the routing.
///
/// The timecode it feeds the generator comes from the same
/// `timecodeSettings.timecode(atPlaybackSeconds:forItem:)` call `LTCOutputHost`
/// makes, which is what makes "LTC and MTC always agree" structural rather than
/// aspirational (ADR-032). When LTC waits for the music, MTC waits too, and starts at
/// the same moment (`PlayerEngine.timecodeStart`).
///
/// Two behaviours differ from the LTC path on purpose:
///
/// - **Any** seek re-cues, not only one over 1.0 s (`MTCLocateGate`) — re-cueing
///   MTC costs a single Full Frame, where LTC costs a buffer re-prime.
/// - The playhead is followed **while paused** too, so a console parked on a cue
///   shows the right time before the operator hits go. Only a Full Frame goes
///   out then; the quarter-frame stream stays stopped, because a stalled stream
///   is non-standard and can read as a broken master.
///
/// Attached via `.mtcOutput(engine:document:)`.
private struct MTCOutputHost: ViewModifier {

    let engine: PlayerEngine
    @ObservedObject var document: CueListDocument
    @ObservedObject private var store = MTCOutputStore.shared
    @StateObject private var output = MTCOutput()

    /// When the last locate went out, for `MTCLocateGate`'s throttle. `@State` so
    /// it survives view-struct recreations.
    @State private var lastLocateAt: TimeInterval?

    /// Whether another song was made active since the document opened.
    @State private var hasChosenSong = false

    private var timecodeSettings: ProjectTimecodeSettings { document.model.timecodeSettings }

    func body(content: Content) -> some View {
        content
            // Published so `MTCStatusPill` can read the generator without the
            // object being threaded through the clock module.
            .environment(\.mtcOutput, output)
            .onChange(of: engine.isPlaying) { _, playing in
                refresh(playing: playing)
            }
            .onChange(of: engine.timecodeStart) { _, _ in
                if engine.isPlaying { refresh(playing: true) }
            }
            .onChange(of: engine.currentTime) { oldValue, newValue in
                handlePlayheadMove(from: oldValue, to: newValue)
            }
            .onChange(of: store.settings) { _, _ in
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: timecodeSettings) { _, _ in
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: document.model.activeItem?.id) { _, _ in
                hasChosenSong = true
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: engine.loadedItem) { _, _ in
                // Not for the song a document opens with: that must not move a
                // console that follows another window (#965).
                guard hasChosenSong else { return }
                refresh(playing: engine.isPlaying)
            }
            .onDisappear { output.stop() }
    }

    // MARK: - Transport

    /// The single decision point for whether the generator runs.
    private func refresh(playing: Bool) {
        let settings = store.settings
        guard settings.isComplete, let timecode = timecode(at: engine.currentTime) else {
            output.stop()
            return
        }
        if playing {
            let now = AVAudioTime.seconds(forHostTime: mach_absolute_time())
            guard let start = MTCLocateGate.start(engine.timecodeStart, currentTime: engine.currentTime, now: now),
                  let first = self.timecode(at: start.seconds) else {
                output.stop()   // LTC is silent too
                return
            }
            output.start(at: first, destinationUID: settings.destinationUID, hostTime: start.hostTime)
        } else {
            output.stop()
            sendLocate(timecode, destinationUID: settings.destinationUID)
        }
    }

    private func handlePlayheadMove(from oldValue: TimeInterval, to newValue: TimeInterval) {
        let settings = store.settings
        guard settings.isComplete, let timecode = timecode(at: newValue) else { return }

        if engine.isPlaying {
            // While LTC runs, it says when it has found the song again.
            guard engine.timecodeStart == .withPlayback, output.isRunning,
                  MTCLocateGate.isSeekWhilePlaying(from: oldValue, to: newValue) else { return }
            output.update(at: timecode)
        } else {
            guard MTCLocateGate.isLocateWhilePaused(from: oldValue, to: newValue) else { return }
            sendLocate(timecode, destinationUID: settings.destinationUID)
        }
    }

    private func timecode(at seconds: TimeInterval) -> Timecode? {
        MTCLocateGate.timecode(at: seconds, loadedClipID: engine.loadedClipID, in: document.model)
    }

    /// Locate the receiver while stopped, throttled so scrubbing the waveform
    /// cannot flood the port.
    private func sendLocate(_ timecode: Timecode, destinationUID: String?) {
        let now = Date.timeIntervalSinceReferenceDate
        guard MTCLocateGate.shouldSend(now: now, lastSentAt: lastLocateAt) else { return }
        lastLocateAt = now
        output.locateWhileStopped(at: timecode, destinationUID: destinationUID)
    }
}

extension View {
    func mtcOutput(engine: PlayerEngine, document: CueListDocument) -> some View {
        modifier(MTCOutputHost(engine: engine, document: document))
    }
}
