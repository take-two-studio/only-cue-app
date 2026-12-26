import AVFoundation
import SwiftUI

/// Drives an `LTCAudioOutput` from the document window's transport: starts LTC on
/// play (at the playhead's timecode, per `ProjectModel.timecodeSettings` and
/// `LTCRoutingStore`), stops on pause, re-cues on a seek, and restarts when the
/// routing or timecode settings change mid-playback. A no-op unless LTC is
/// enabled and a channel is assigned to it (`LTCRoutingSettings.isComplete`).
///
/// When the routing assigns Track L / R channels and a media item is loaded, it
/// also mutes `AVPlayer`'s own audio output and installs a `ProgramAudioTap` so
/// the media's program audio is replayed through the LTC engine onto those
/// channels — the routed device then carries only what the engine produces, never
/// a sum of LTC and program audio. Mirrors the `.exportSheet` / `.oscServerHost`
/// host-modifier pattern so `DocumentView`'s body stays under the
/// `type_body_length` cap.
///
/// It is also the single owner of the source-audio *music-only* tap on the plain
/// `AVPlayer` path: when a clip has an LTC channel — detected, or named by the
/// user whether or not it decodes (#864) — and its per-clip mode is music-only
/// (`playsOriginalSourceAudio == false`), and the program-audio tap is NOT active, it installs a `MusicOnlyTap` to silence the LTC channel in place.
/// The two taps are mutually exclusive — at most one is ever on `item.audioMix`.
///
/// Attached via `.ltcOutput(engine:document:)`.
private struct LTCOutputHost: ViewModifier {

    let engine: PlayerEngine
    @ObservedObject var document: CueListDocument
    @ObservedObject private var routingStore = LTCRoutingStore.shared
    @StateObject private var output = LTCAudioOutput()

    /// Reused for the host's lifetime — the tap pushes into it, `LTCAudioOutput`
    /// drains it. ~1 s of stereo @ 48 kHz, comfortably above the engine's
    /// `primeCount` lead. `@State` so it survives view-struct recreations.
    @State private var programRing = ProgramAudioRingBuffer(capacityFrames: 48_000)
    @State private var programTap: ProgramAudioTap?

    /// The plain-path music-only tap and the active clip's striped-LTC track. The
    /// track is decoded via the shared cache (so it does not re-scan when
    /// `StripedTimecodeHost` already scanned the same clip).
    @State private var musicOnlyTap: MusicOnlyTap?
    /// The tap already on an item that is about to enter the player. Separate from
    /// `musicOnlyTap`, which is still filtering the outgoing clip.
    @State private var preparedTap: MusicOnlyTap?
    @State private var stripedTrack: StripedTimecodeTrack?

    /// The channel to filter from the player's current item. Follows the active
    /// clip only once that clip is the one loaded: until then the outgoing clip is
    /// still audible and must keep its own filter (#864).
    @State private var filteredChannel: Int?

    /// `engine.jumpCount` as of the last `currentTime` change.
    @State private var seenJumps = 0

    private var timecodeSettings: ProjectTimecodeSettings { document.model.timecodeSettings }

    /// The channel to keep out of the active clip's playback. The channel count
    /// is not needed: both taps leave mono and out-of-range channels alone.
    private var excludedChannel: Int? {
        guard let item = document.model.activeItem, !item.playsOriginalSourceAudio else { return nil }
        return LTCChannelFilter.excludedChannel(
            selection: item.ltcChannelSelection, track: stripedTrack, channelCount: nil
        )
    }

    func body(content: Content) -> some View {
        content
            // Published so `LTCStatusPill` can read the engine without the object
            // being threaded through the clock module (#796).
            .environment(\.ltcOutput, output)
            .onChange(of: engine.isPlaying) { _, playing in
                refresh(playing: playing)
            }
            .onChange(of: engine.currentTime) { oldValue, newValue in
                let isJump = engine.jumpCount != seenJumps
                if isJump { seenJumps = engine.jumpCount }
                guard output.isRunning,
                      LTCRecueGate.needsRecue(from: oldValue, to: newValue, isJump: isJump),
                      let item = document.model.activeItem else { return }
                output.update(at: timecodeSettings.timecode(atPlaybackSeconds: newValue, forItem: item))
            }
            .onChange(of: routingStore.settings) { _, _ in
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: timecodeSettings) { _, _ in
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: document.model.activeItem?.ltcMuted ?? false) { _, newMuted in
                output.setLTCMuted(newMuted)
            }
            .task(id: StripedTimecodeKey(document.model.activeItem)) {
                // Decode the active clip's striped LTC (shared cache), mirroring
                // `StripedTimecodeHost`. Start from the remembered track so going
                // back to Auto does not let the tone through while the scan runs.
                let item = document.model.activeItem
                stripedTrack = LTCFallback.resolve(
                    detected: nil,
                    remembered: item?.rememberedLTC,
                    selection: item?.ltcChannelSelection ?? .auto
                )
                // Resolve via the remembered-LTC fallback (#754): a flaky scan
                // must not drop the music-only tap and bleed the tone to the room.
                let decoded = await MediaImporter.resolvedStripedTimecode(for: item)
                guard !Task.isCancelled else { return }
                stripedTrack = decoded
            }
            // Covers a channel selection (and its undo), a finished scan, and the
            // source-audio toggle. Only the filter depends on these, so the LTC
            // engine keeps running: a restart is a dropout at the console.
            .onChange(of: excludedChannel) { _, _ in
                updateFilter()
            }
            .onChange(of: engine.loadedItem, initial: true) { _, _ in
                // Install the music-only tap when a clip loads even while paused:
                // `attach` is async, so gating it on play would leak LTC on the
                // first rendered frames.
                refresh(playing: engine.isPlaying)
            }
            .onAppear { engine.prepareItem = { await prepare($0, for: $1) } }
            .onDisappear { teardown() }
    }

    /// The single decision point for the LTC engine transport and for which of
    /// the two mutually-exclusive taps is on `item.audioMix`.
    private func refresh(playing: Bool) {
        adoptPreparedTap()
        let item = engine.loadedItem
        let mediaItem = document.model.activeItem
        let routing = routingStore.settings
        let ltcOutputActive = playing && routing.isComplete && mediaItem != nil
        let wantsProgramAudio = ltcOutputActive && routing.hasTrackChannels && item != nil

        if ltcOutputActive, let mediaItem {
            output.start(
                at: timecodeSettings.timecode(atPlaybackSeconds: engine.currentTime, forItem: mediaItem),
                routing: routing,
                programRing: wantsProgramAudio ? programRing : nil
            )
            // Honour the active clip's persisted mute on fresh start (handles the
            // case where the clip began muted before play).
            output.setLTCMuted(mediaItem.ltcMuted)
        } else {
            output.stop()
        }

        if wantsProgramAudio, output.isRunning, let item {
            // Program-audio path: the LTC engine replays the program audio, so the
            // music-only source tap must yield the audioMix to `ProgramAudioTap`.
            removeMusicOnlyTap()
            if engine.loadedClipID == mediaItem?.id { filteredChannel = excludedChannel }
            installTap(on: item)
            engine.setAudioMuted(true)
        } else {
            removeTap()
            engine.setAudioMuted(false)
            updateFilter()
        }
    }

    /// Filters `item` before it enters the player. Goes by the selection and the
    /// remembered track: an Auto clip never scanned before has neither, and is
    /// filtered once its scan finds the channel.
    private func prepare(_ item: AVPlayerItem, for clipID: MediaItem.ID?) async {
        preparedTap?.detach()
        preparedTap = nil
        guard let mediaItem = document.model.items.first(where: { $0.id == clipID }),
              !mediaItem.playsOriginalSourceAudio,
              let channel = LTCChannelFilter.excludedChannel(
                selection: mediaItem.ltcChannelSelection,
                track: LTCFallback.resolve(
                    detected: nil, remembered: mediaItem.rememberedLTC, selection: mediaItem.ltcChannelSelection
                ),
                channelCount: nil
              ) else { return }
        let tap = MusicOnlyTap(ltcChannel: channel)
        preparedTap = tap
        await tap.attach(to: item)
    }

    /// Takes over the prepared tap once its item is the one in the player.
    private func adoptPreparedTap() {
        guard let preparedTap, let item = engine.loadedItem, preparedTap.attachedItem === item else { return }
        removeMusicOnlyTap()
        musicOnlyTap = preparedTap
        filteredChannel = preparedTap.ltcChannel
        self.preparedTap = nil
    }

    /// Brings whichever tap is in use in line with the channel to filter. Leaves
    /// it alone while the next clip is still loading.
    private func updateFilter() {
        adoptPreparedTap()
        guard engine.loadedClipID == document.model.activeItem?.id else { return }
        let changed = filteredChannel != excludedChannel
        filteredChannel = excludedChannel
        guard let item = engine.loadedItem else {
            removeMusicOnlyTap()
            return
        }
        if programTap != nil {
            if changed { installTap(on: item) }
        } else if let filteredChannel {
            // Plain path: mute the source LTC channel when the clip is music-only.
            installMusicOnlyTap(on: item, ltcChannel: filteredChannel)
        } else {
            removeMusicOnlyTap()
        }
    }

    private func installTap(on item: AVPlayerItem) {
        removeTap()
        // Music-only mode: exclude the LTC channel from the program audio fed to
        // the routed Track channels — the same decision the plain path makes.
        let tap = ProgramAudioTap(
            ring: programRing,
            renderSampleRate: output.currentRenderSampleRate ?? 48_000,
            ltcChannel: filteredChannel
        )
        programTap = tap
        Task { @MainActor in
            // Bail if a teardown/replace happened while the asset's tracks loaded.
            guard programTap === tap else { return }
            await tap.attach(to: item)
        }
    }

    private func removeTap() {
        programTap?.detach()
        programTap = nil
    }

    /// Idempotent: leaves an already-attached tap for this same channel in place,
    /// so repeated refreshes don't thrash `item.audioMix`.
    private func installMusicOnlyTap(on item: AVPlayerItem, ltcChannel: Int) {
        if let existing = musicOnlyTap, existing.ltcChannel == ltcChannel, existing.attachedItem === item {
            return
        }
        removeMusicOnlyTap()
        let tap = MusicOnlyTap(ltcChannel: ltcChannel)
        musicOnlyTap = tap
        Task { @MainActor in
            // Bail if a teardown/replace happened while the asset's tracks loaded.
            guard musicOnlyTap === tap else { return }
            await tap.attach(to: item)
        }
    }

    private func removeMusicOnlyTap() {
        musicOnlyTap?.detach()
        musicOnlyTap = nil
    }

    private func teardown() {
        engine.prepareItem = nil
        preparedTap?.detach()
        preparedTap = nil
        output.stop()
        removeTap()
        removeMusicOnlyTap()
        engine.setAudioMuted(false)
    }
}

extension View {
    func ltcOutput(engine: PlayerEngine, document: CueListDocument) -> some View {
        modifier(LTCOutputHost(engine: engine, document: document))
    }
}
