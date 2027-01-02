import AVFoundation
import CoreAudio

/// Renders a continuous LTC signal onto a chosen Core Audio output device — the
/// `AVAudioEngine` half of epic #33's generator. Given the timecode at the
/// current playhead, the project framerate, and `LTCRoutingSettings`, it opens
/// an engine on the routed device and streams `LTCSchedule` buffers onto an
/// `AVAudioPlayerNode`, with the mono LTC fanned onto every channel the routing
/// assigned to `ChannelRole.ltc` (#655) and silence on the others. When a
/// `ProgramAudioRingBuffer` is supplied to `start` (the media's program audio,
/// captured by `ProgramAudioTap`), an `AVAudioSourceNode` plays it onto
/// the routing's `trackLeft` / `trackRight` channels so the LTC channel never
/// sums with program audio. Reports `AVAudioEngineConfigurationChange` (device
/// disconnect / sample-rate change) through `onDeviceChange`.
///
/// Caller responsibilities (see `LTCAudioOutput` consumers): call `start`/`stop`
/// alongside transport play/pause, and `begin` once the song plays and after a seek.
///
/// **Not headless-testable** — the engine + device wiring needs real Core Audio
/// hardware. The pure parts (`LTCSchedule`, `makeBuffer`) are unit-tested; this
/// class is verified by running the app against an interface.
@MainActor
final class LTCAudioOutput: ObservableObject {

    /// Whether the engine runs. LTC goes out unless `isWaitingForMusic`.
    @Published private(set) var isRunning = false
    /// The engine runs, but LTC stays silent until `begin`, to start together with the
    /// music on the Track channels (#970) or with the player's clock (#985).
    @Published private(set) var isWaitingForMusic = false
    /// The most recent failure (e.g. the routed device vanished), for UI to surface.
    @Published private(set) var lastError: String?

    /// Audio buffers kept scheduled ahead of the play head — enough that a brief
    /// main-actor stall (the buffer-refill hops through it) won't underrun.
    private let primeCount = 5
    /// Target wall-clock length of one scheduled buffer.
    private let bufferTargetSeconds: TimeInterval = 0.1

    private let engine = AVAudioEngine()
    private let playerNode = AVAudioPlayerNode()
    /// Sums the LTC node and the program source before the output node — the output
    /// node has a single input bus, so the two can't both connect to it
    /// directly (the second `connect` would disconnect the first). The mixer's
    /// input and output formats are both `renderFormat` (same discrete channel
    /// layout), so it passes channels through 1:1 rather than downmixing.
    private let mixerNode = AVAudioMixerNode()
    private var schedule: LTCSchedule?
    /// Render format + LTC channel of the active engine connection — set by
    /// `restartEngine`, read by `scheduleOneBuffer` (so the off-thread completion
    /// handler hops back to `self` rather than capturing them across the actor).
    private var renderFormat: AVAudioFormat?
    /// The channels carrying LTC — the same signal is written to each (#655).
    private var ltcChannels: [Int] = []
    /// When true, the LTC channel emits silence on the next render block. The
    /// encoder keeps running so toggling is instant (no re-cue glitch). Toggled
    /// by `LTCOutputHost` from `MediaItem.ltcMuted` on the active item.
    private var isLTCMuted = false

    /// Carries the media's program audio onto the Track L / R channels while LTC
    /// runs (`LTCOutputHost` mutes `AVPlayer`'s own output and feeds `programRing`
    /// via a `ProgramAudioTap`). `nil` without program audio or Track channels.
    private var programSource: AVAudioSourceNode?
    private var programRing: ProgramAudioRingBuffer?

    /// Buffers handed to `playerNode` that haven't reported completion yet — the
    /// current lead. `topUpBuffers` schedules until this reaches `primeCount`.
    private var outstandingBuffers = 0
    /// Bumped on every rebuild / `stop` / `begin`. Completion handlers capture
    /// the generation they were scheduled under and ignore themselves once it's
    /// stale, so a superseded schedule's late completions don't skew the count.
    private var pumpGeneration = 0
    /// Periodically calls `topUpBuffers` on the main queue — a refill path that
    /// doesn't depend on the completion-handler chain being serviced promptly, so
    /// a brief main-actor stall can't drain the player-node queue.
    private var refillTimer: DispatchSourceTimer?

    /// What `start` was last told — used to rebuild after a config change.
    private var pendingStart: (timecode: Timecode, routing: LTCRoutingSettings)?
    private var configObserver: NSObjectProtocol?

    /// The device has gone away or changed its format, which stopped the engine. The
    /// caller starts it again: only it knows where the song is by now (#983).
    var onDeviceChange: (() -> Void)?
    /// What LTC last started or moved to.
    var startTimecode: Timecode? { schedule?.startTimecode }

    /// The sample rate of the active engine connection (the routed device's
    /// rate), or `nil` when not running — `LTCOutputHost` matches the program tap
    /// to it.
    var currentRenderSampleRate: Double? { renderFormat?.sampleRate }

    init() {
        engine.attach(playerNode)
        engine.attach(mixerNode)
        configObserver = NotificationCenter.default.addObserver(
            forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.handleConfigurationChange() }
        }
    }

    deinit {
        if let configObserver { NotificationCenter.default.removeObserver(configObserver) }
        refillTimer?.cancel()
    }

    // MARK: - Transport hooks

    /// Begin (or restart) LTC output at `timecode`, on the device + channel(s)
    /// the `routing` specifies. If `programRing` is non-nil and the routing
    /// assigns Track channels, the engine also plays whatever is pushed into it
    /// onto those channels. A no-op with a recorded error if `routing` has no LTC
    /// channel assigned. With `waitsForMusic`, LTC and the music stay silent until `begin`.
    func start(
        at timecode: Timecode,
        routing: LTCRoutingSettings,
        programRing: ProgramAudioRingBuffer? = nil,
        waitsForMusic: Bool = false
    ) {
        guard !routing.ltcChannels.isEmpty else {
            lastError = "No output channel is assigned to LTC."
            return
        }
        pendingStart = (timecode, routing)
        self.programRing = programRing
        isWaitingForMusic = waitsForMusic
        if waitsForMusic { programRing?.hold() } else { programRing?.release(at: nil) }
        restartEngine()
    }

    /// Ends the wait, or moves LTC after a jump: the music plays from `musicTime` and LTC
    /// from `timecode` at `ltcTime`, both host times in seconds.
    func begin(at timecode: Timecode, ltcTime: TimeInterval, musicTime: TimeInterval) {
        guard isRunning, let pending = pendingStart, let format = renderFormat else { return }
        isWaitingForMusic = false
        pumpGeneration += 1
        outstandingBuffers = 0
        playerNode.stop()
        pendingStart = (timecode, pending.routing)
        schedule = makeSchedule(at: timecode, amplitude: pending.routing.amplitude, format: format)
        topUpBuffers()
        programRing?.release(at: musicTime)
        playerNode.play(at: AVAudioTime(hostTime: AVAudioTime.hostTime(forSeconds: ltcTime)))
    }

    /// Stop LTC output and release the device.
    func stop() {
        pumpGeneration += 1
        stopRefillTimer()
        playerNode.stop()
        engine.stop()
        engine.reset()
        removeProgramSource()
        schedule = nil
        renderFormat = nil
        pendingStart = nil
        outstandingBuffers = 0
        programRing = nil
        ltcChannels = []
        isRunning = false
        isWaitingForMusic = false
    }

    /// How long LTC has played since `begin`, and when that was, both in seconds. Counted
    /// by the device, whose clock drifts away from the host's over a long song.
    var elapsed: (seconds: TimeInterval, hostTime: TimeInterval)? {
        guard isRunning, !isWaitingForMusic, let node = playerNode.lastRenderTime, node.isHostTimeValid,
              let played = playerNode.playerTime(forNodeTime: node), played.sampleRate > 0 else { return nil }
        return (Double(played.sampleTime) / played.sampleRate, AVAudioTime.seconds(forHostTime: node.hostTime))
    }

    /// Lets the music go on at `time` without moving LTC.
    func playMusic(at time: TimeInterval) {
        programRing?.release(at: time)
    }

    private func makeSchedule(at timecode: Timecode, amplitude: Float, format: AVAudioFormat) -> LTCSchedule {
        LTCSchedule(
            startTimecode: timecode,
            sampleRate: format.sampleRate,
            framesPerBuffer: LTCSchedule.framesPerBuffer(forTargetSeconds: bufferTargetSeconds, rate: timecode.rate),
            amplitude: amplitude
        )
    }

    // MARK: - Engine lifecycle

    func handleConfigurationChange() {
        guard isRunning else { return }
        onDeviceChange?()
    }

    private func restartEngine() {
        guard let pending = pendingStart else { return }
        pumpGeneration += 1
        stopRefillTimer()
        playerNode.stop()
        engine.stop()
        engine.reset()
        removeProgramSource()
        outstandingBuffers = 0
        isRunning = false
        lastError = nil

        do {
            try engine.outputNode.selectDevice(uid: pending.routing.deviceUID)
            let outputFormat = engine.outputNode.outputFormat(forBus: 0)
            guard let renderFormat = Self.renderFormat(
                channelCount: max(1, Int(outputFormat.channelCount)),
                sampleRate: outputFormat.sampleRate
            ) else {
                throw LTCAudioOutputError.unsupportedOutputFormat
            }
            engine.connect(playerNode, to: mixerNode, format: renderFormat)
            connectProgramSource(routing: pending.routing, format: renderFormat)
            engine.connect(mixerNode, to: engine.outputNode, format: renderFormat)
            self.renderFormat = renderFormat
            ltcChannels = pending.routing.ltcChannels
            schedule = isWaitingForMusic
                ? nil
                : makeSchedule(at: pending.timecode, amplitude: pending.routing.amplitude, format: renderFormat)

            // What the tap delivers while the device is away and while it opens would
            // stay ahead of everything after it. Flushed before as well, or its first
            // moment would be heard.
            programRing?.flush()
            try engine.start()
            programRing?.flush()
            if !isWaitingForMusic { playerNode.play() }
            topUpBuffers()
            startRefillTimer()
            isRunning = true
        } catch {
            schedule = nil
            isRunning = false
            isWaitingForMusic = false
            lastError = (error as? LTCAudioOutputError)?.description ?? error.localizedDescription
        }
    }

    /// Made anew for each start: it is tied to one ring, one routing and one format.
    private func connectProgramSource(routing: LTCRoutingSettings, format: AVAudioFormat) {
        guard let programRing else { return }
        let (left, right) = Self.programChannels(routing, channelCount: Int(format.channelCount))
        guard !left.isEmpty || !right.isEmpty else { return }
        let source = Self.programSource(programRing, format: format, left: left, right: right)
        engine.attach(source)
        engine.connect(source, to: mixerNode, format: format)
        programSource = source
    }

    private func removeProgramSource() {
        if let programSource { engine.detach(programSource) }
        programSource = nil
    }

    // MARK: - Buffer pump

    /// Schedule buffers until the player-node lead reaches `primeCount`. Called
    /// from priming, from each buffer's completion handler, and from the refill
    /// timer — whichever notices the lead is short first.
    private func topUpBuffers() {
        guard isRunningOrPriming else { return }
        let needed = Self.buffersToSchedule(outstanding: outstandingBuffers, target: primeCount)
        for _ in 0..<needed { scheduleOneBuffer() }
    }

    private func scheduleOneBuffer() {
        guard isRunningOrPriming, let format = renderFormat, var currentSchedule = schedule else { return }
        let buffer = currentSchedule.nextBuffer()
        schedule = currentSchedule
        let samples = Self.mutedSamples(buffer.samples, isMuted: isLTCMuted)
        // Write the same LTC samples to every assigned LTC channel (#655).
        let entries = ltcChannels.map { (samples: samples, channel: $0) }
        guard let pcm = Self.makeBuffer(channels: entries, format: format) else { return }
        outstandingBuffers += 1
        let generation = pumpGeneration
        // `AVAudioPlayerNode` invokes this on an internal engine thread, not the
        // main queue — hop to the main actor (a bare `assumeIsolated` would trap).
        playerNode.scheduleBuffer(pcm) { [weak self] in
            Task { @MainActor in self?.bufferDidComplete(generation: generation) }
        }
    }

    private func bufferDidComplete(generation: Int) {
        guard generation == pumpGeneration else { return }   // a superseded schedule's late completion
        outstandingBuffers = max(0, outstandingBuffers - 1)
        topUpBuffers()
    }

    /// `true` while we should keep the pipeline topped up — either fully running,
    /// or in the priming burst right before `isRunning` flips true.
    private var isRunningOrPriming: Bool { schedule != nil && engine.isRunning }

    // MARK: - Refill timer

    private func startRefillTimer() {
        stopRefillTimer()
        let interval = bufferTargetSeconds / 2
        let timer = DispatchSource.makeTimerSource(queue: .main)
        timer.schedule(deadline: .now() + interval, repeating: interval)
        timer.setEventHandler { [weak self] in
            MainActor.assumeIsolated { self?.topUpBuffers() }
        }
        refillTimer = timer
        timer.resume()
    }

    private func stopRefillTimer() {
        refillTimer?.cancel()
        refillTimer = nil
    }

    var amplitude: Float? { pendingStart?.routing.amplitude }

    /// Changes the level from the next scheduled buffer on, without a restart.
    func setAmplitude(_ amplitude: Float) {
        guard let pending = pendingStart else { return }
        pendingStart = (pending.timecode, pending.routing.settingAmplitude(amplitude))
        schedule?.amplitude = amplitude
    }

    /// Toggle whether the LTC channel emits silence on the next render block.
    /// The encoder keeps running. Idempotent.
    func setLTCMuted(_ muted: Bool) {
        isLTCMuted = muted
    }
}

enum LTCAudioOutputError: Error, CustomStringConvertible {
    case deviceUnavailable
    case unsupportedOutputFormat

    var description: String {
        switch self {
        case .deviceUnavailable: "The selected audio output device is unavailable."
        case .unsupportedOutputFormat: "The audio output device's format isn't supported."
        }
    }
}
