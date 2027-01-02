import AVFoundation
import Combine
import Observation
import QuartzCore

@Observable
@MainActor
final class PlayerEngine {

    private(set) var currentTime: TimeInterval = 0
    /// `CACurrentMediaTime()` captured when `currentTime` was last updated by
    /// the periodic observer (or `seek`). `PlayheadInterpolator` slides the
    /// rendered playhead forward from this anchor between observer ticks.
    private(set) var currentTimeObservedAt: TimeInterval = CACurrentMediaTime()
    private(set) var rate: Float = 0
    private(set) var duration: TimeInterval = 0

    /// The item `load(asset:)` last put into `player`. `AVPlayer.currentItem` is
    /// invisible to Observation, so a view that has to act on every new item,
    /// even while paused, observes this instead (#864).
    private(set) var loadedItem: AVPlayerItem?
    /// The clip `loadedItem` was loaded for. Not always the active clip: that one
    /// changes first and its file loads a moment later.
    private(set) var loadedClipID: MediaItem.ID?

    /// Awaited on every new item before it reaches `player`. A playing player
    /// starts on a new item at once, so anything that must hold from its first
    /// sample, such as the LTC filter, has to be in place by then (#864).
    @ObservationIgnored
    var prepareItem: ((AVPlayerItem, MediaItem.ID?) async -> Void)?

    /// Called just before `player` starts to play `loadedItem`, also when a song that is
    /// loaded during playback takes over. `isPlaying` is heard of too late to catch the
    /// first sound (#970).
    @ObservationIgnored
    var willPlay: (() -> Void)?

    /// Called after every seek that took the loaded song to its target, with the host time
    /// in seconds at which it began and its number in `seeksBegun` (#985).
    @ObservationIgnored
    var didSeek: ((_ began: TimeInterval, _ number: Int) -> Void)?
    /// How many seeks have begun, so that what waits after one can tell that another came.
    @ObservationIgnored
    private(set) var seeksBegun = 0

    /// Where the song is at a host time, both in seconds.
    struct Clock: Equatable {
        let position: TimeInterval
        let hostTime: TimeInterval

        /// Whether the clock ran on from `earlier` without a jump or a pause.
        func isContinuation(of earlier: Self) -> Bool {
            abs((position - earlier.position) - (hostTime - earlier.hostTime)) < 0.002
        }
    }

    /// The player's own clock, or `nil` while it stands still. It starts some time after
    /// `play()`, and `currentTime` only hears of it up to a tick later.
    var clock: Clock? {
        guard let timebase = player.currentItem?.timebase, CMTimebaseGetRate(timebase) > 0 else { return nil }
        let host = CMClockGetHostTimeClock()
        let now = CMClockGetTime(host)
        return Clock(
            position: CMTimeGetSeconds(CMSyncConvertTime(now, from: host, to: timebase)),
            hostTime: CMTimeGetSeconds(now)
        )
    }

    /// When timecode starts after Play. With the music on Track channels, LTC waits for
    /// its first sound, and MIDI timecode has to start at the same moment (ADR-032).
    enum TimecodeStart: Equatable {
        case withPlayback
        case waiting
        /// `position` in the song goes out at `hostTime`, both in seconds.
        case at(position: TimeInterval, hostTime: TimeInterval)
    }
    /// Set by `LTCOutputHost`.
    var timecodeStart: TimecodeStart = .withPlayback

    /// Bumped by every `load` and `unload`, so a load still preparing its item
    /// does not replace the one that came after it.
    @ObservationIgnored
    private var loadGeneration = 0
    /// True while the next item is being prepared: `player` still holds the
    /// outgoing one, so `play()` waits rather than starting that.
    @ObservationIgnored
    private var isPreparing = false
    @ObservationIgnored
    private var playsWhenPrepared = false

    /// User-facing playback rate. Range `[0.1, 3.0]`, snapped to 0.1.
    /// Distinct from `rate`, which reflects `AVPlayer.rate` (0 when paused).
    /// `playbackRate` is the rate `play()` will apply to the player.
    private(set) var playbackRate: Float = 1.0

    var isPlaying: Bool { rate > 0 }

    /// Whether a song is playing or on its way. Between two songs nothing plays,
    /// though the show goes on (#941).
    ///
    /// A new song is loaded twice, by `startSong` and by `DocumentView` because the
    /// active item changed. When the other load takes over, `play()` waits for it;
    /// when it is late, the song goes on in the item it brings.
    var isPlayingOrStartingSong: Bool {
        songStarts > 0 || playsWhenPrepared || player.rate > 0
    }
    /// How many `startSong` calls are running. Next Song twice in a row makes two.
    private var songStarts = 0

    /// Audio-output pipeline latency (seconds) of the current default output
    /// device, refreshed on each `play()`. `PlayheadInterpolator` subtracts it
    /// so the rendered playhead tracks what is *audible now* (#611). Refreshed
    /// at play-time (not init) because the output device can change between
    /// playback sessions.
    private(set) var outputLatency: TimeInterval = 0

    @ObservationIgnored
    private let outputLatencyProvider: () -> TimeInterval

    @ObservationIgnored
    let player: AVPlayer

    @ObservationIgnored
    private var timeObserver: Any?

    /// Publishes `()` when the currently-loaded `AVPlayerItem` reaches its end
    /// via natural playback. Programmatic `seek(to: duration)` does NOT fire
    /// this — AVFoundation only emits `didPlayToEndTimeNotification` on natural
    /// arrival at the boundary.
    let mediaDidReachEnd = PassthroughSubject<Void, Never>()

    @ObservationIgnored
    private var endOfMediaObserver: NSObjectProtocol?

    /// Last user intent: `true` between `play()` and the next `pause()` /
    /// `unload()`. `setPlaybackRate(_:)` pushes the new rate to `AVPlayer.rate`
    /// while this is `true`, regardless of whether the player has actually
    /// started yet (on slower hosts `player.rate` lags behind intent).
    @ObservationIgnored
    private var wantsToPlay = false

    /// Whether the loaded song played to its end and nothing has moved the
    /// playhead since.
    @ObservationIgnored
    private var isAtEnd = false

    init(
        player: AVPlayer = AVPlayer(),
        outputLatencyProvider: @escaping () -> TimeInterval = { AudioOutputLatency.currentSeconds() }
    ) {
        self.player = player
        self.outputLatencyProvider = outputLatencyProvider
        observeTime()
    }

#if DEBUG
    /// Test seam — directly sets `currentTime` without an `AVPlayer` round-trip.
    /// Production code must go through `seek(to:)` instead.
    func debugSetCurrentTime(_ seconds: TimeInterval) {
        currentTime = seconds
        currentTimeObservedAt = CACurrentMediaTime()
    }
#endif

    deinit {
        if let timeObserver {
            player.removeTimeObserver(timeObserver)
        }
        if let endOfMediaObserver {
            NotificationCenter.default.removeObserver(endOfMediaObserver)
        }
    }

    func load(asset: AVAsset, for clipID: MediaItem.ID? = nil) async {
        let item = AVPlayerItem(asset: asset)
        item.audioTimePitchAlgorithm = .spectral
        loadGeneration += 1
        let generation = loadGeneration
        isPreparing = true
        await prepareItem?(item, clipID)
        guard generation == loadGeneration else { return }
        isPreparing = false
        isAtEnd = false
        let goesOn = player.rate > 0
        loadedClipID = clipID
        loadedItem = item
        rate = 0
        currentTime = 0
        // A playing player starts on the item as soon as it has it.
        if goesOn { willPlay?() }
        player.replaceCurrentItem(with: item)
        rebindEndOfMediaObserver(to: item)
        if playsWhenPrepared || goesOn {
            playsWhenPrepared = false
            play()
        }
        if let cmDuration = try? await asset.load(.duration) {
            duration = CMTimeGetSeconds(cmDuration)
        }
    }

    func unload() async {
        loadGeneration += 1
        isPreparing = false
        playsWhenPrepared = false
        wantsToPlay = false
        isAtEnd = false
        player.pause()
        player.replaceCurrentItem(with: nil)
        loadedClipID = nil
        loadedItem = nil
        unbindEndOfMediaObserver()
        rate = 0
        currentTime = 0
        duration = 0
    }

    /// Runs `work`, which makes another song active, loads it and plays it.
    /// `isPlayingOrStartingSong` is true from this call until `work` returns, whether the
    /// song plays by then or could not be loaded.
    @discardableResult
    func startSong(_ work: @escaping @MainActor () async -> Void) -> Task<Void, Never> {
        songStarts += 1
        return Task {
            await work()
            songStarts -= 1
        }
    }

    /// Does nothing at the end of a song, until a seek or another song (#965).
    /// `player` would stop again at once without reporting it, so timecode output
    /// would run on. It also keeps a stray key from starting the song over.
    func play() {
        wasPausedLast = false
        guard isPreparing || !isAtEnd else { return }
        wantsToPlay = true
        guard !isPreparing else {
            playsWhenPrepared = true
            return
        }
        outputLatency = outputLatencyProvider()
        if player.rate == 0, loadedItem != nil { willPlay?() }
        player.play()
        // Set after play() so AVPlayer's timeControlStatus flips first; otherwise
        // it can snap rate back to 1.0.
        player.rate = playbackRate
        rate = player.rate
        // Re-anchor the time observation to "now" at the instant rate flips >0
        // (#537). While paused, `currentTimeObservedAt` ages; without this the
        // interpolator would extrapolate currentTime forward by the whole paused
        // gap on resume (jump) until the next observer tick snaps it back. This
        // also covers the scrub-resume path, which calls play() after seek().
        currentTimeObservedAt = CACurrentMediaTime()
    }

    /// How often somebody paused or stopped playback, for what plays only after a wait.
    @ObservationIgnored
    private(set) var pauses = 0
    /// Whether that was the last thing asked for, and not Play.
    @ObservationIgnored
    private var wasPausedLast = false

    /// For a seek or a load that plays when it is done: not if playback was paused or
    /// stopped meanwhile, or the show would start after Stop (#919).
    func play(unlessPausedSince earlier: Int) {
        if earlier == pauses || !wasPausedLast { play() }
    }

    /// Pauses for a moment, or because a cue was reached. Nobody asked for silence, so a
    /// song that is on its way still starts.
    func pauseWithoutRequest() {
        wantsToPlay = false
        playsWhenPrepared = false
        player.pause()
        rate = player.rate
    }

    func pause() {
        pauses += 1
        wasPausedLast = true
        pauseWithoutRequest()
    }

    func toggle() {
        if rate > 0 { pause() } else { play() }
    }

    /// Mute / unmute the player's own audio output. The LTC output path uses this
    /// to silence program audio on `AVPlayer` while it is re-routed through the
    /// LTC `AVAudioEngine`'s Track channels. Idempotent.
    func setAudioMuted(_ muted: Bool) {
        player.volume = muted ? 0 : 1
    }

    func seek(to seconds: TimeInterval) async {
        isAtEnd = false
        let began = CACurrentMediaTime()
        let item = loadedItem
        seeksBegun += 1
        let number = seeksBegun
        let target = CMTime(seconds: seconds, preferredTimescale: 600)
        let isThere = await player.seek(to: target, toleranceBefore: .zero, toleranceAfter: .zero)
        // Again: the end may have been reported while the seek was on its way.
        isAtEnd = false
        currentTime = seconds
        currentTimeObservedAt = CACurrentMediaTime()
        // Another seek or another song can cut it short.
        if isThere, item === loadedItem { didSeek?(began, number) }
    }

    // MARK: - Playback rate

    /// Allowed playback rate range, inclusive.
    static let playbackRateRange: ClosedRange<Float> = 0.1...3.0
    /// Snap step for `setPlaybackRate(_:)`.
    static let playbackRateStep: Float = 0.1

    /// Set the playback rate, clamped to `playbackRateRange` and snapped to the
    /// nearest `playbackRateStep`. If the player is currently playing, the live
    /// `AVPlayer.rate` is updated to match.
    ///
    /// LTC interlock is enforced by callers (the keymap action + menu item);
    /// this method does not consult LTC state so unit tests can drive the rate
    /// without standing up a routing store.
    func setPlaybackRate(_ rate: Float) {
        let range = Self.playbackRateRange
        let step = Self.playbackRateStep
        let clamped = min(max(rate, range.lowerBound), range.upperBound)
        let snapped = (clamped / step).rounded() * step
        playbackRate = min(max(snapped, range.lowerBound), range.upperBound)
        // Push to AVPlayer whenever the user has called play() — checking
        // `player.rate > 0` is unreliable because rate lags intent on slow hosts
        // (AVPlayer.rate stays at 0 while the item is still buffering).
        if wantsToPlay {
            player.rate = playbackRate
        }
    }

    /// Increment / decrement by `delta` (typically ±0.1). Clamps via `setPlaybackRate(_:)`.
    func nudgePlaybackRate(by delta: Float) {
        setPlaybackRate(playbackRate + delta)
    }

    /// Reset to 1.0×.
    func resetPlaybackRate() {
        setPlaybackRate(1.0)
    }

    private func rebindEndOfMediaObserver(to item: AVPlayerItem) {
        unbindEndOfMediaObserver()
        endOfMediaObserver = NotificationCenter.default.addObserver(
            forName: AVPlayerItem.didPlayToEndTimeNotification,
            object: item,
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.handleEnd() }
        }
    }

    /// `player` has stopped, but the periodic observer gets no more calls to say so.
    private func handleEnd() {
        wantsToPlay = false
        isAtEnd = true
        rate = 0
        mediaDidReachEnd.send(())
    }

    private func unbindEndOfMediaObserver() {
        if let endOfMediaObserver {
            NotificationCenter.default.removeObserver(endOfMediaObserver)
        }
        endOfMediaObserver = nil
    }

    private func observeTime() {
        let interval = CMTime(seconds: 1.0 / 60.0, preferredTimescale: 600)
        timeObserver = player.addPeriodicTimeObserver(
            forInterval: interval,
            queue: .main
        ) { [weak self] time in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.currentTime = CMTimeGetSeconds(time)
                self.currentTimeObservedAt = CACurrentMediaTime()
                self.rate = self.player.rate
            }
        }
    }
}
