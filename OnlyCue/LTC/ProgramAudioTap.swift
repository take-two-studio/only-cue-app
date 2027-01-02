import AVFoundation
import MediaToolbox
import os

/// Mutable state shared between a `ProgramAudioTap` and its C callbacks via the
/// tap's storage pointer. File-scoped so the callback free functions below can
/// reach it.
private final class ProgramTapContext {
    let ring: ProgramAudioRingBuffer
    let renderSampleRate: Double
    /// LTC channel to exclude (music-only mode). `nil` = no exclusion, so the
    /// source buffer feeds the downmix untouched — byte-identical to the original.
    let ltcChannel: Int?
    /// Told about the first sound, and about the first one after each jump.
    let onStart: (@MainActor @Sendable (ProgramAudioTap.Start) -> Void)?
    var start: ProgramAudioStart?
    var converter: AVAudioConverter?
    var sourceFormat: AVAudioFormat?
    var outputFormat: AVAudioFormat?
    private let isDetached = OSAllocatedUnfairLock(initialState: false)

    /// After this, nothing more is pushed, though the player may call the tap again.
    func detach() {
        isDetached.withLock { $0 = true }
    }

    /// For the first sound after a start or a jump: it waits until the host has planned
    /// it, and what is left from before a jump is not heard any more.
    func hold() {
        isDetached.withLock {
            guard !$0 else { return }
            ring.hold()
            ring.flush()
        }
    }

    func push(_ samples: [Float]) {
        isDetached.withLock { if !$0 { ring.push(interleavedStereo: samples) } }
    }

    init(
        ring: ProgramAudioRingBuffer,
        renderSampleRate: Double,
        ltcChannel: Int?,
        onStart: (@MainActor @Sendable (ProgramAudioTap.Start) -> Void)?
    ) {
        self.ring = ring
        self.renderSampleRate = renderSampleRate
        self.ltcChannel = ltcChannel
        self.onStart = onStart
    }
}

/// Siphons an `AVPlayerItem`'s program audio via an `MTAudioProcessingTap`,
/// resamples it to a stereo interleaved Float32 stream at the LTC engine's render
/// sample rate, and pushes it into a `ProgramAudioRingBuffer` for `LTCAudioOutput`
/// to play onto the Track L / Track R channels. While a tap is attached the host
/// (`LTCOutputHost`) also mutes `AVPlayer` directly, so this is the only path the
/// program audio takes.
///
/// Not headless-testable — it needs a live, rendering `AVPlayerItem`. Verified by
/// running the app. The realtime `process` callback only converts and pushes
/// (with a brief unfair-lock hold inside the ring buffer); the converter and its
/// output buffer are created once per `prepare`.
@MainActor
final class ProgramAudioTap {

    private let ring: ProgramAudioRingBuffer
    private let renderSampleRate: Double
    private let ltcChannel: Int?
    private let onStart: (@MainActor @Sendable (Start) -> Void)?
    private weak var item: AVPlayerItem?
    private var tap: MTAudioProcessingTap?
    private var context: ProgramTapContext?
    /// Bumped by every `detach`, so an `attach` still loading tracks when its tap
    /// is removed does not install a mix that nothing owns (#864).
    private var generation = 0

    /// The first sound of the music, already in the ring buffer.
    struct Start: Sendable {
        /// Its position in the song, in seconds.
        let position: TimeInterval
        /// The earliest host time, in seconds, at which it can be played without running
        /// dry before the next block comes.
        let time: TimeInterval
    }

    /// With `onStart`, everything before the first sound is left out. It is called for
    /// that sound, and for the first one after each jump during playback (#985).
    init(
        ring: ProgramAudioRingBuffer,
        renderSampleRate: Double,
        ltcChannel: Int? = nil,
        onStart: (@MainActor @Sendable (Start) -> Void)? = nil
    ) {
        self.onStart = onStart
        self.ring = ring
        self.renderSampleRate = renderSampleRate > 0 ? renderSampleRate : 48_000
        self.ltcChannel = ltcChannel
    }

    /// Install the tap onto `item`'s first audio track. No-op if the item has no
    /// audio track or the tap can't be created. Replaces any tap this object
    /// previously attached. Async because the asset's track list is loaded
    /// asynchronously (synchronous `tracks(withMediaType:)` is deprecated and can
    /// raise on macOS 13+).
    func attach(to item: AVPlayerItem) async {
        detach()
        let attachGeneration = generation
        let audioTracks = try? await item.asset.loadTracks(withMediaType: .audio)
        guard attachGeneration == generation, let track = audioTracks?.first else { return }
        attach(to: item, track: track)
    }

    /// The audio track to tap, if the item's tracks are loaded and it has one.
    static func loadedTrack(of item: AVPlayerItem) -> AVAssetTrack? {
        guard case .loaded(let tracks) = item.asset.status(of: .tracks) else { return nil }
        return tracks.first { $0.mediaType == .audio }
    }

    /// As `attach(to:)`, at once: the player may start right after.
    func attach(to item: AVPlayerItem, track: AVAssetTrack) {
        detach()
        let context = ProgramTapContext(
            ring: ring, renderSampleRate: renderSampleRate, ltcChannel: ltcChannel, onStart: onStart
        )
        let clientInfo = Unmanaged.passRetained(context).toOpaque()
        var callbacks = MTAudioProcessingTapCallbacks(
            version: kMTAudioProcessingTapCallbacksVersion_0,
            clientInfo: clientInfo,
            init: programTapInit,
            finalize: programTapFinalize,
            prepare: programTapPrepare,
            unprepare: programTapUnprepare,
            process: programTapProcess
        )

        var tapOut: MTAudioProcessingTap?
        let status = MTAudioProcessingTapCreate(
            kCFAllocatorDefault, &callbacks, kMTAudioProcessingTapCreationFlag_PostEffects, &tapOut
        )
        guard status == noErr, let createdTap = tapOut else {
            Unmanaged<ProgramTapContext>.fromOpaque(clientInfo).release()
            return
        }

        let parameters = AVMutableAudioMixInputParameters(track: track)
        parameters.audioTapProcessor = createdTap
        let mix = AVMutableAudioMix()
        mix.inputParameters = [parameters]
        item.audioMix = mix

        tap = createdTap
        self.context = context
        self.item = item
    }

    /// Remove the tap from the item and release it (the retained context is freed
    /// by the tap's `finalize` callback). Flushes the ring buffer.
    func detach() {
        generation += 1
        context?.detach()
        context = nil
        item?.audioMix = nil
        item = nil
        tap = nil
        ring.flush()
    }
}

// MARK: - C callbacks (free functions so the C-function-pointer conversion works)

private func tapContext(_ tap: MTAudioProcessingTap) -> ProgramTapContext {
    Unmanaged<ProgramTapContext>.fromOpaque(MTAudioProcessingTapGetStorage(tap)).takeUnretainedValue()
}

private func programTapInit(
    _ tap: MTAudioProcessingTap,
    _ clientInfo: UnsafeMutableRawPointer?,
    _ tapStorageOut: UnsafeMutablePointer<UnsafeMutableRawPointer?>
) {
    tapStorageOut.pointee = clientInfo
}

private func programTapFinalize(_ tap: MTAudioProcessingTap) {
    Unmanaged<ProgramTapContext>.fromOpaque(MTAudioProcessingTapGetStorage(tap)).release()
}

private func programTapPrepare(
    _ tap: MTAudioProcessingTap, _ maxFrames: CMItemCount, _ processingFormat: UnsafePointer<AudioStreamBasicDescription>
) {
    let context = tapContext(tap)
    guard let source = AVAudioFormat(streamDescription: processingFormat) else { return }
    guard let output = AVAudioFormat(
        commonFormat: .pcmFormatFloat32,
        sampleRate: context.renderSampleRate,
        channels: 2,
        interleaved: true
    ) else { return }
    context.sourceFormat = source
    context.outputFormat = output
    context.converter = AVAudioConverter(from: source, to: output)
    if context.onStart != nil { context.start = ProgramAudioStart(sampleRate: source.sampleRate) }
}

/// How many of a block's frames come before the music, or all of them.
private func programTapLeadIn(_ context: ProgramTapContext, position: CMTime, frames: Int) -> (frames: Int, start: TimeInterval?) {
    guard context.start != nil else { return (0, nil) }
    if let found = context.start?.find(position: CMTimeGetSeconds(position), frames: frames) {
        context.hold()
        return (found.frame, found.position)
    }
    return (context.start?.isFound == true ? 0 : frames, nil)
}

/// Blocks come just as the one before is used up, so a first block that is cut short
/// has to wait for what it lacks, plus some time for the next one to arrive.
private func programTapDidStart(_ context: ProgramTapContext, at position: TimeInterval, missing: TimeInterval) {
    let now = AVAudioTime.seconds(forHostTime: mach_absolute_time())
    let start = ProgramAudioTap.Start(position: position, time: now + missing + 0.05)
    if let onStart = context.onStart { Task { @MainActor in onStart(start) } }
}

private func programTapUnprepare(_ tap: MTAudioProcessingTap) {
    let context = tapContext(tap)
    context.converter = nil
    context.sourceFormat = nil
    context.outputFormat = nil
}

// swiftlint:disable:next function_parameter_count
private func programTapProcess(
    _ tap: MTAudioProcessingTap,
    _ numberFrames: CMItemCount,
    _ flags: MTAudioProcessingTapFlags,
    _ bufferListInOut: UnsafeMutablePointer<AudioBufferList>,
    _ numberFramesOut: UnsafeMutablePointer<CMItemCount>,
    _ flagsOut: UnsafeMutablePointer<MTAudioProcessingTapFlags>
) {
    let context = tapContext(tap)
    var range = CMTimeRange.invalid
    let status = MTAudioProcessingTapGetSourceAudio(tap, numberFrames, bufferListInOut, flagsOut, &range, numberFramesOut)
    guard status == noErr,
          numberFramesOut.pointee > 0,
          let source = context.sourceFormat,
          let output = context.outputFormat,
          let converter = context.converter,
          let inBuffer = AVAudioPCMBuffer(pcmFormat: source, bufferListNoCopy: bufferListInOut)
    else { return }
    inBuffer.frameLength = AVAudioFrameCount(numberFramesOut.pointee)

    // Music-only mode: drop the LTC channel and center the music BEFORE the
    // N→stereo downmix, so the routed Track channels carry no LTC tone. No-op
    // when `ltcChannel` is nil (default) — the byte-identical original path.
    if let ltcChannel = context.ltcChannel {
        MusicOnlyMixer.applyInPlace(to: inBuffer, excludingChannel: ltcChannel)
    }

    let outCapacity = AVAudioFrameCount(
        (Double(inBuffer.frameLength) * output.sampleRate / source.sampleRate).rounded(.up)
    ) + 16
    guard let outBuffer = AVAudioPCMBuffer(pcmFormat: output, frameCapacity: outCapacity) else { return }

    var fed = false
    var conversionError: NSError?
    converter.convert(to: outBuffer, error: &conversionError) { _, statusOut in
        if fed { statusOut.pointee = .noDataNow; return nil }
        fed = true
        statusOut.pointee = .haveData
        return inBuffer
    }
    guard conversionError == nil, outBuffer.frameLength > 0,
          let interleaved = outBuffer.floatChannelData?[0] else { return }
    let leadIn = programTapLeadIn(context, position: range.start, frames: Int(inBuffer.frameLength))
    let skipped = min(
        Int((Double(leadIn.frames) * output.sampleRate / source.sampleRate).rounded()), Int(outBuffer.frameLength)
    )
    let sampleCount = (Int(outBuffer.frameLength) - skipped) * 2   // interleaved stereo
    context.push(Array(UnsafeBufferPointer(start: interleaved + skipped * 2, count: sampleCount)))
    if let position = leadIn.start {
        programTapDidStart(context, at: position, missing: Double(leadIn.frames) / source.sampleRate)
    }
}
