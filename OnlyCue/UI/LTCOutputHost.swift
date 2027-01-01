import AVFoundation
import SwiftUI

/// Drives an `LTCAudioOutput` from the document window's transport: starts LTC on
/// play (at the playhead's timecode, per `ProjectModel.timecodeSettings` and
/// `LTCRoutingStore`), stops on pause, re-cues on a seek, and restarts when the
/// routing or timecode settings change mid-playback. A no-op unless LTC is
/// enabled and a channel is assigned to it (`LTCRoutingSettings.isComplete`).
///
/// Normal playback is muted while LTC goes to the same device, or the two would be
/// mixed on the LTC channel (#915).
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
    @ObservedObject var routingStore: LTCRoutingStore
    @ObservedObject var defaultOutput: DefaultAudioOutput
    @StateObject private var output = LTCAudioOutput()

    /// Reused for the host's lifetime — the tap pushes into it, the LTC device
    /// drains it. ~1 s of stereo @ 48 kHz, far more than the tap delivers at once,
    /// and a reserve of ~21 ms. `@State` so it survives view-struct recreations.
    @State private var programRing = ProgramAudioRingBuffer(capacityFrames: 48_000, reserveFrames: 1_024)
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

    /// A `currentTime` jump larger than this between observations is treated as a
    /// seek (normal playback advances ~0.1 s per tick).
    private let seekThreshold: TimeInterval = 1.0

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
                guard output.isRunning,
                      abs(newValue - oldValue) > seekThreshold,
                      let item = document.model.activeItem else { return }
                output.update(at: timecodeSettings.timecode(atPlaybackSeconds: newValue, forItem: item))
            }
            .onChange(of: routingStore.settings) { _, _ in
                refresh(playing: engine.isPlaying)
            }
            .onChange(of: defaultOutput.uid) { _, _ in
                defaultOutputChanged()
            }
            .onChange(of: output.isRunning) { _, running in
                if !running { ltcEnded() }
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
                let decoded = await MediaImporter.resolvedStripedTimecode(for: item).track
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
        } else {
            removeTap()
            updateFilter()
        }
        updateMute()
    }

    private func defaultOutputChanged() {
        if routingStore.settings.deviceUID == nil {
            refresh(playing: engine.isPlaying)   // LTC moves along
        } else {
            updateMute()
        }
    }

    /// LTC can end by itself, when its device goes away. The show goes on with sound,
    /// and without the clip's own LTC in it. Asked anew, because LTC may have been
    /// started again before this is called.
    private func ltcEnded() {
        guard ltcFailed else { return }
        removeTap()
        updateFilter()
        updateMute()
    }

    private var ltcFailed: Bool { engine.isPlaying && !output.isRunning }

    /// Mutes normal playback while the tap carries it, and for as long as it would mix
    /// onto the LTC channel. The second does not wait for play: the player starts
    /// before this host hears of it.
    private func updateMute() {
        let mixesWithLTC = routingStore.settings.sharesDevice(withDefaultOutput: defaultOutput.uid)
        engine.setAudioMuted(programTap != nil || (mixesWithLTC && !ltcFailed))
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
    @MainActor
    func ltcOutput(
        engine: PlayerEngine,
        document: CueListDocument,
        routing: LTCRoutingStore? = nil,
        defaultOutput: DefaultAudioOutput? = nil
    ) -> some View {
        modifier(LTCOutputHost(
            engine: engine,
            document: document,
            routingStore: routing ?? .shared,
            defaultOutput: defaultOutput ?? .shared
        ))
    }
}
