import AVFoundation
import SwiftUI

/// Drives an `LTCAudioOutput` from the document window's transport: starts LTC on
/// play (at the playhead's timecode, per `ProjectModel.timecodeSettings` and
/// `LTCRoutingStore`), stops on pause, moves it after a seek, and restarts when the
/// routing, the timecode settings or the device change mid-playback. A no-op unless LTC
/// is enabled and a channel is assigned to it (`LTCRoutingSettings.isComplete`). A change
/// of the level alone goes to the running output, without a restart.
///
/// With Track channels it starts before the player does, and LTC then waits for the
/// first sound of the music, so that both leave the device together (#970). Without them
/// LTC follows the player's clock. After a jump it does the same again (#985).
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
/// Attached via `.ltcOutput(engine:document:)`.
struct LTCOutputHost: ViewModifier {

    let engine: PlayerEngine
    @ObservedObject var document: CueListDocument
    @ObservedObject var routingStore: LTCRoutingStore
    @ObservedObject var defaultOutput: DefaultAudioOutput
    @StateObject var output = LTCAudioOutput()

    /// Reused for the host's lifetime — the tap pushes into it, the LTC device
    /// drains it. 1 s of stereo @ 192 kHz, far more than the tap delivers at once,
    /// and a reserve of ~21 ms. `@State` so it survives view-struct recreations.
    @State var programRing = ProgramAudioRingBuffer(capacityFrames: 192_000, reserveFrames: 1_024)
    @State var programTap: ProgramAudioTap?
    /// What LTC was last started for with Track channels, so that hearing of it again
    /// does not start it again.
    @State var session: LTCSession?
    /// The start or the tap that LTC goes by, so that news from an older one is ignored.
    @State var waitID: UUID?
    /// The last attempt to go by the player's clock.
    @State var followID: UUID?
    /// Where LTC last started or moved to: a position in the song at a host time.
    @State var ltcStart: PlayerEngine.Clock?
    /// Whether the last jump went to where the song has no more sound.
    @State var isPastSound = false
    /// The last first sound that the tap reported after a start or a jump: when, and its
    /// position in the song.
    @State var lastSound = PlayerEngine.Clock(position: 0, hostTime: 0)

    var currentSession: LTCSession? {
        guard let item = engine.loadedItem, let clipID = clip?.id else { return nil }
        return LTCSession(
            item: ObjectIdentifier(item), clipID: clipID, routing: routingStore.settings, timecodeSettings: timecodeSettings
        )
    }

    /// The plain-path music-only tap and the active clip's striped-LTC track. The
    /// track is decoded via the shared cache (so it does not re-scan when
    /// `StripedTimecodeHost` already scanned the same clip).
    @State var musicOnlyTap: MusicOnlyTap?
    /// The tap already on an item that is about to enter the player. Separate from
    /// `musicOnlyTap`, which is still filtering the outgoing clip.
    @State var preparedTap: MusicOnlyTap?
    @State var stripedTrack: StripedTimecodeTrack?

    /// The channel to filter from the player's current item. Follows the active
    /// clip only once that clip is the one loaded: until then the outgoing clip is
    /// still audible and must keep its own filter (#864).
    @State var filteredChannel: Int?

    var timecodeSettings: ProjectTimecodeSettings { document.model.timecodeSettings }

    /// The channel to keep out of the active clip's playback. The channel count
    /// is not needed: both taps leave mono and out-of-range channels alone.
    var excludedChannel: Int? {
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
            .onChange(of: routingStore.settings) { old, new in
                routingChanged(from: old, to: new)
            }
            .onChange(of: defaultOutput.uid) { _, _ in
                defaultOutputChanged()
            }
            .onChange(of: defaultOutput.deviceUIDs) { old, new in
                // Its device is back (#983), or the default output may be ready by now.
                let uid = routingStore.settings.deviceUID
                let isBack = uid.map { new.contains($0) && !old.contains($0) } ?? true
                if ltcFailed, isBack { start(playing: true) }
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
            .onAppear { connect() }
            .onDisappear { teardown() }
    }

    func connect() {
        engine.prepareItem = {
            await prepare($0, for: $1)
            // For `start`, which cannot wait for them.
            let tracks = try? await $0.asset.load(.tracks)
            _ = try? await tracks?.first { $0.mediaType == .audio }?.load(.timeRange)
        }
        engine.willPlay = {
            guard routingStore.settings.isComplete else { return }
            if routingStore.settings.hasTrackChannels {
                start(playing: true)
            } else {
                // LTC starts when this host hears of it. MIDI timecode must not go ahead.
                engine.timecodeStart = .waiting
            }
            // A pause right after Play, or a song that cannot play, never shows in `isPlaying`.
            Task { @MainActor in
                if !engine.isPlaying { return start(playing: false) }
                // Nor does a pause and a play right after each other.
                try? await Task.sleep(for: .milliseconds(100))
                if engine.isPlaying, engine.timecodeStart == .waiting, !output.isWaitingForMusic { start(playing: true) }
            }
        }
        engine.didSeek = { jumped(since: $0, seek: $1) }
        output.onDeviceChange = { start(playing: engine.isPlaying) }
    }

    func routingChanged(from old: LTCRoutingSettings, to new: LTCRoutingSettings) {
        guard output.isRunning, old.settingAmplitude(new.amplitude) == new else {
            return refresh(playing: engine.isPlaying)
        }
        // A restart for each step of the slider would be a dropout at the console.
        output.setAmplitude(new.amplitude)
        session?.routing = new
    }

    /// The song that plays. The active one may still be loading.
    var clip: MediaItem? {
        document.model.items.first { $0.id == engine.loadedClipID } ?? document.model.activeItem
    }

    /// Starts or stops LTC, unless it already runs for just this.
    func refresh(playing: Bool) {
        if playing, output.isRunning, session != nil, session == currentSession { return }
        start(playing: playing)
    }

    /// The single decision point for the LTC engine transport and for which of
    /// the two mutually-exclusive taps is on `item.audioMix`.
    func start(playing: Bool) {
        session = nil
        waitID = nil
        isPastSound = false
        ltcStart = nil
        adoptPreparedTap()
        let item = engine.loadedItem
        let mediaItem = clip
        let routing = routingStore.settings
        let ltcOutputActive = playing && routing.isComplete && mediaItem != nil
        let wantsProgramAudio = ltcOutputActive && routing.hasTrackChannels && item != nil
        let musicTrack = wantsProgramAudio ? item.flatMap(ProgramAudioTap.loadedTrack) : nil

        if ltcOutputActive, let mediaItem {
            output.start(
                at: timecodeSettings.timecode(atPlaybackSeconds: engine.currentTime, forItem: mediaItem),
                routing: routing,
                programRing: wantsProgramAudio ? programRing : nil,
                waitsForMusic: item != nil
            )
            // Honour the active clip's persisted mute on fresh start (handles the
            // case where the clip began muted before play).
            output.setLTCMuted(mediaItem.ltcMuted)
        } else {
            output.stop()
        }

        engine.timecodeStart = output.isWaitingForMusic ? .waiting : .withPlayback

        if wantsProgramAudio, output.isRunning, let item {
            // Program-audio path: the LTC engine replays the program audio, so the
            // music-only source tap must yield the audioMix to `ProgramAudioTap`.
            removeMusicOnlyTap()
            if engine.loadedClipID == document.model.activeItem?.id { filteredChannel = excludedChannel }
            session = currentSession
            installTap(on: item)
            if musicTrack == nil { followPlayer() }
        } else {
            removeTap()
            updateFilter()
            if output.isWaitingForMusic { followPlayer() }
        }
        updateMute()
    }

    func defaultOutputChanged() {
        if routingStore.settings.deviceUID == nil {
            start(playing: engine.isPlaying)   // LTC moves along
        } else {
            updateMute()
        }
    }

    /// LTC can end by itself, when its device goes away. The show goes on with sound,
    /// and without the clip's own LTC in it. Asked anew, because LTC may have been
    /// started again before this is called.
    func ltcEnded() {
        guard ltcFailed else { return }
        engine.timecodeStart = .withPlayback
        removeTap()
        updateFilter()
        updateMute()
    }

    var ltcFailed: Bool { engine.isPlaying && !output.isRunning }

    /// Mutes normal playback while the tap carries it, and for as long as it would mix
    /// onto the LTC channel. The second does not wait for play: the player starts
    /// before this host hears of it.
    func updateMute() {
        let mixesWithLTC = routingStore.settings.sharesDevice(withDefaultOutput: defaultOutput.uid)
        engine.setAudioMuted(programTap != nil || (mixesWithLTC && !ltcFailed))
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
