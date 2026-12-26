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

    /// Bumped by every `load` and `unload`, so a load still preparing its item
    /// does not replace the one that came after it.
    @ObservationIgnored
    private var loadGeneration = 0
    /// True while the next item is being prepared: `player` still holds the
    /// outgoing one, so `play()` waits rather than starting that.
    @ObservationIgnored
    private var isPreparing = false
    /// A `play()` that waits for the next item, or for `release()`.
    private var playsWhenPrepared = false

    /// Counts the seeks made with `isJump`, for `LTCOutputHost`: it leaves its
    /// generator running through short moves unless one of these caused them.
    @ObservationIgnored
    private(set) var jumpCount = 0

    /// Where the player is going, between `hold(at:)` and `release()` (#898).
    @ObservationIgnored
    private(set) var heldPosition: TimeInterval?
    /// Whether someone moved the landing since `hold(at:)`. A `play()` does not
    /// count: it may belong to a seek from before.
    @ObservationIgnored
    private(set) var isHoldTakenOver = false
    /// The length of the loaded song while `duration` is that of the next one.
    @ObservationIgnored
    private var loadedDuration: TimeInterval?
    /// Whether playback starts at `release()`.
    var playsWhenReleased: Bool { heldPosition != nil && playsWhenPrepared }

    /// User-facing playback rate. Range `[0.1, 3.0]`, snapped to 0.1.
    /// Distinct from `rate`, which reflects `AVPlayer.rate` (0 when paused).
    /// `playbackRate` is the rate `play()` will apply to the player.
    private(set) var playbackRate: Float = 1.0

    var isPlaying: Bool { rate > 0 }
    /// Also true while a `play()` waits. What `toggle()` and its buttons go by, or
    /// playback that is about to start could not be stopped.
    var isPlayingOrStarting: Bool { isPlaying || playsWhenPrepared }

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
        player.replaceCurrentItem(with: item)
        loadedClipID = clipID
        loadedItem = item
        loadedDuration = nil
        rebindEndOfMediaObserver(to: item)
        rate = 0
        currentTime = heldPosition ?? 0
        if playsWhenPrepared, heldPosition == nil {
            playsWhenPrepared = false
            play()
        }
        if let cmDuration = try? await asset.load(.duration) {
            guard generation == loadGeneration else { return }
            let seconds = CMTimeGetSeconds(cmDuration)
            if loadedDuration == nil { duration = seconds } else { loadedDuration = seconds }
        }
    }

    func unload() async {
        loadGeneration += 1
        isPreparing = false
        playsWhenPrepared = false
        wantsToPlay = false
        player.pause()
        player.replaceCurrentItem(with: nil)
        loadedClipID = nil
        loadedItem = nil
        unbindEndOfMediaObserver()
        rate = 0
        currentTime = 0
        duration = 0
        loadedDuration = nil
    }

    func play() {
        wantsToPlay = true
        guard !isPreparing, heldPosition == nil else {
            playsWhenPrepared = true
            return
        }
        outputLatency = outputLatencyProvider()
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

    func pause() {
        wantsToPlay = false
        playsWhenPrepared = false
        player.pause()
        rate = player.rate
    }

    /// Announces that the player is on its way to `seconds`, to play from there at
    /// `release()`. Until then `pause()` and `play()` only decide whether it will,
    /// and `seek(to:)` only changes where: the caller takes the player to
    /// `heldPosition`.
    ///
    /// A stopped player reports that position at once. Playback that is running
    /// goes on, and reports where it is.
    ///
    /// - Parameter newDuration: the length of the song it goes to, if that is not
    ///   loaded yet.
    func hold(at seconds: TimeInterval, newDuration: TimeInterval? = nil) {
        isHoldTakenOver = false
        wantsToPlay = true
        playsWhenPrepared = true
        if let newDuration {
            loadedDuration = loadedDuration ?? duration
            duration = newDuration
        }
        moveHold(to: seconds)
    }

    private func moveHold(to seconds: TimeInterval) {
        heldPosition = seconds
        if rate == 0 { report(seconds) }
    }

    func release() {
        guard heldPosition != nil else { return }
        heldPosition = nil
        guard playsWhenPrepared, !isPreparing else { return }
        playsWhenPrepared = false
        play()
    }

    /// Ends the hold without starting playback, and reports what is loaded again.
    func cancelHold() {
        guard heldPosition != nil else { return }
        heldPosition = nil
        playsWhenPrepared = false
        wantsToPlay = player.rate > 0
        report(player.currentTime().seconds)
        duration = loadedDuration ?? duration
        loadedDuration = nil
    }

    private func report(_ seconds: TimeInterval) {
        currentTime = seconds
        currentTimeObservedAt = CACurrentMediaTime()
    }

    func toggle() {
        if isPlayingOrStarting { pause() } else { play() }
    }

    /// Mute / unmute the player's own audio output. The LTC output path uses this
    /// to silence program audio on `AVPlayer` while it is re-routed through the
    /// LTC `AVAudioEngine`'s Track channels. Idempotent.
    func setAudioMuted(_ muted: Bool) {
        player.volume = muted ? 0 : 1
    }

    /// - Parameter isJump: the seek that ends a `hold(at:)`.
    func seek(to seconds: TimeInterval, isJump: Bool = false) async {
        if heldPosition != nil, !isJump {
            isHoldTakenOver = true
            return moveHold(to: seconds)
        }
        let target = CMTime(seconds: seconds, preferredTimescale: 600)
        await player.seek(to: target, toleranceBefore: .zero, toleranceAfter: .zero)
        if isJump { jumpCount += 1 }
        // A hold that began or moved meanwhile has another position to report.
        guard heldPosition == nil || (isJump && heldPosition == seconds) else { return }
        report(seconds)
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
        // Not while `play()` is put off: setting the rate would start the player.
        if wantsToPlay, !playsWhenPrepared {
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
            MainActor.assumeIsolated {
                self?.mediaDidReachEnd.send(())
            }
        }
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
                self.rate = self.player.rate
                guard self.heldPosition == nil || self.rate > 0 else { return }
                self.report(CMTimeGetSeconds(time))
            }
        }
    }
}
