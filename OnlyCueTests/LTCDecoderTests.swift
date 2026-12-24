import XCTest
@testable import OnlyCue

final class LTCDecoderTests: XCTestCase {

    private func tc(
        _ hours: Int, _ minutes: Int, _ seconds: Int, _ frames: Int, _ rate: SMPTEFramerate = .fps30
    ) -> Timecode {
        guard let timecode = Timecode(hours: hours, minutes: minutes, seconds: seconds, frames: frames, rate: rate) else {
            preconditionFailure("invalid test timecode")
        }
        return timecode
    }

    /// Encode a run of frames, decode it back, and check we recover a contiguous
    /// run of timecodes ending at `start + count - 1` (the leading frame or two
    /// can be lost while the demodulator phase-locks).
    private func assertRoundTrips(
        from start: Timecode, count: Int, sampleRate: Double, file: StaticString = #filePath, line: UInt = #line
    ) {
        let samples = LTCFrameStream(startTimecode: start, sampleRate: sampleRate).samples(frameCount: count)
        let decoded = LTCDecoder.decode(samples: samples, sampleRate: sampleRate)
        XCTAssertGreaterThanOrEqual(decoded.count, count - 2, "should recover most frames", file: file, line: line)
        XCTAssertFalse(decoded.isEmpty, file: file, line: line)

        // Whatever it recovered must be a contiguous run of the encoded
        // sequence (the leading and/or trailing frame can be lost while the
        // demodulator phase-locks / when the signal is truncated mid-bit).
        let recovered = decoded.map(\.timecode)
        let expectedFull = (0..<count).map { Timecode(frameCount: start.frameCount + $0, rate: start.rate) }
        guard let firstRecovered = recovered.first, let offset = expectedFull.firstIndex(of: firstRecovered) else {
            XCTFail("first recovered timecode not in the encoded run", file: file, line: line)
            return
        }
        XCTAssertLessThanOrEqual(offset, 1, "should lose at most the leading frame", file: file, line: line)
        XCTAssertEqual(recovered, Array(expectedFull[offset..<(offset + recovered.count)]), file: file, line: line)
        XCTAssertGreaterThanOrEqual(offset + recovered.count, count - 1, "should lose at most the trailing frame", file: file, line: line)
        // And the rate (incl. drop-frame) round-trips.
        XCTAssertEqual(decoded.first?.timecode.rate, start.rate, file: file, line: line)
    }

    func test_roundTrip_30fps_48k() {
        assertRoundTrips(from: tc(1, 23, 45, 12), count: 6, sampleRate: 48_000)
    }

    func test_roundTrip_25fps_48k() {
        assertRoundTrips(from: tc(0, 0, 0, 0, .fps25), count: 6, sampleRate: 48_000)
    }

    func test_roundTrip_24fps_48k() {
        assertRoundTrips(from: tc(10, 30, 0, 5, .fps24), count: 6, sampleRate: 48_000)
    }

    func test_roundTrip_dropFrame_recoversDropFrameRate() {
        // Spans a minute boundary: 00:00:59;28 → ;29 → 00:01:00;02 → ;03 ...
        assertRoundTrips(from: tc(0, 0, 59, 28, .fps30drop), count: 6, sampleRate: 48_000)
    }

    func test_roundTrip_44100() {
        assertRoundTrips(from: tc(2, 0, 0, 0), count: 6, sampleRate: 44_100)
    }

    func test_startSample_isMonotonicAndFrameSpaced() {
        let start = tc(0, 0, 10, 0, .fps25)
        let sampleRate = 48_000.0
        let stream = LTCFrameStream(startTimecode: start, sampleRate: sampleRate)
        let decoded = LTCDecoder.decode(samples: stream.samples(frameCount: 5), sampleRate: sampleRate)
        XCTAssertGreaterThanOrEqual(decoded.count, 2)
        for index in 1..<decoded.count {
            let delta = decoded[index].startSample - decoded[index - 1].startSample
            // One frame apart, within a few samples of slack for crossing jitter.
            XCTAssertEqual(Double(delta), Double(stream.samplesPerFrame), accuracy: 3)
        }
    }

    func test_decode_silence_yieldsNothing() {
        XCTAssertTrue(LTCDecoder.decode(samples: [Float](repeating: 0, count: 4_800), sampleRate: 48_000).isEmpty)
    }

    func test_decode_tooShort_yieldsNothing() {
        XCTAssertTrue(LTCDecoder.decode(samples: [0.5, -0.5, 0.5], sampleRate: 48_000).isEmpty)
    }

    func test_decode_noise_doesNotCrashAndYieldsNoValidFrames() {
        var generator = SystemRandomNumberGenerator()
        let noise = (0..<48_000).map { _ in Float.random(in: -1...1, using: &generator) }
        // Random sign flips will never align into 80-bit sync-word-terminated frames.
        XCTAssertTrue(LTCDecoder.decode(samples: noise, sampleRate: 48_000).isEmpty)
    }

    func test_frame_bitsRoundTripThroughRawInit() {
        let original = LTCFrame(timecode: tc(7, 8, 9, 10))
        let rewrapped = LTCFrame(bits: original.bits)
        XCTAssertEqual(rewrapped, original)
        XCTAssertTrue(rewrapped.isWellFormed)
        XCTAssertEqual(rewrapped.timecode(framesPerSecond: 30), tc(7, 8, 9, 10))
    }

    func test_frame_timecode_nilForUnsupportedRate() {
        let frame = LTCFrame(timecode: tc(0, 0, 0, 0))
        XCTAssertNil(frame.timecode(framesPerSecond: 60))
        XCTAssertNil(frame.timecode(framesPerSecond: 23))
    }

    func test_smpteFramerate_matching() {
        XCTAssertEqual(SMPTEFramerate.matching(framesPerSecond: 24, isDropFrame: false), .fps24)
        XCTAssertEqual(SMPTEFramerate.matching(framesPerSecond: 25, isDropFrame: false), .fps25)
        XCTAssertEqual(SMPTEFramerate.matching(framesPerSecond: 30, isDropFrame: false), .fps30)
        XCTAssertEqual(SMPTEFramerate.matching(framesPerSecond: 30, isDropFrame: true), .fps30drop)
        XCTAssertNil(SMPTEFramerate.matching(framesPerSecond: 25, isDropFrame: true))
        XCTAssertNil(SMPTEFramerate.matching(framesPerSecond: 60, isDropFrame: false))
    }

    // MARK: - Silent lead-in (#793)

    /// Mimics the dither mp3 decoding leaves in "digital silence": amplitude
    /// 2e-5 with the sign flipping every sample. The real file measured a
    /// 2.35e-5 peak with 95998 of 96000 samples non-zero; alternating signs
    /// is that case at its worst, and is deterministic.
    private func silenceDither(seconds: Double, sampleRate: Double) -> [Float] {
        let count = Int(seconds * sampleRate)
        return (0..<count).map { $0 % 2 == 0 ? Float(2e-5) : Float(-2e-5) }
    }

    func test_decode_ltcPrecededBySilentLeadIn_stillDecodes() {
        let sampleRate = 48_000.0
        let start = tc(8, 0, 0, 18, .fps30)
        let stream = LTCFrameStream(startTimecode: start, sampleRate: sampleRate)
        let samples = silenceDither(seconds: 2.0, sampleRate: sampleRate)
            + stream.samples(frameCount: 30)

        let frames = LTCDecoder.decode(samples: samples, sampleRate: sampleRate)

        XCTAssertGreaterThanOrEqual(frames.count, 28, "expected ~30 frames, got \(frames.count)")
        XCTAssertEqual(frames.first?.timecode.rate, .fps30)
        // The demodulator can lose the leading frame while it phase-locks — the
        // same tolerance `assertRoundTrips` above allows on a clean signal.
        let firstOffset = (frames.first?.timecode.frameCount ?? -1) - start.frameCount
        XCTAssertTrue(
            (0...1).contains(firstOffset),
            "first frame should be the start or the one after it, got offset \(firstOffset)"
        )
        XCTAssertGreaterThanOrEqual(
            frames.first?.startSample ?? 0,
            96_000 - 100,
            "the first frame must sit after the 2 s lead-in, not inside it"
        )
    }

    func test_decode_pureSilenceDither_findsNothing() {
        // Pins the global-reference constraint: a buffer that is *only* noise
        // must be rejected by the RMS floor, not normalised up to it.
        let samples = silenceDither(seconds: 2.0, sampleRate: 48_000.0)
        XCTAssertTrue(LTCDecoder.decode(samples: samples, sampleRate: 48_000.0).isEmpty)
    }

    func test_decode_loudNonLTCTone_findsNoFrames() {
        // The more permissive front end must not invent frames in music.
        let sampleRate = 48_000.0
        let samples = (0..<Int(sampleRate * 2)).map { index in
            Float(0.5 * sin(2.0 * Double.pi * 440.0 * Double(index) / sampleRate))
        }
        XCTAssertTrue(LTCDecoder.decode(samples: samples, sampleRate: sampleRate).isEmpty)
    }

    // MARK: - Programme bleed (#864)

    /// Two-sample polarity flips: what music bleeding into the LTC channel does
    /// to the transition stream, reduced to something deterministic.
    private func addingBleed(to samples: [Float], every stride: Int) -> [Float] {
        var output = samples
        for start in Swift.stride(from: stride, to: samples.count - 2, by: stride) {
            output[start] = -output[start]
            output[start + 1] = -output[start + 1]
        }
        return output
    }

    func test_decode_sparseShortTransitions_doNotDefeatDetection() {
        let sampleRate = 48_000.0
        for rate in [SMPTEFramerate.fps24, .fps25, .fps30] {
            let start = tc(1, 0, 0, 0, rate)
            let clean = LTCFrameStream(startTimecode: start, sampleRate: sampleRate).samples(frameCount: 60)
            // Five hits in two seconds: only the frames they land on may be lost.
            let frames = LTCDecoder.decode(
                samples: addingBleed(to: clean, every: clean.count / 6 + 5), sampleRate: sampleRate
            )

            XCTAssertGreaterThanOrEqual(frames.count, 48, "\(rate): got \(frames.count) of 60")
            XCTAssertEqual(frames.first?.timecode.rate, rate)
            XCTAssertTrue(LTCAudioReader.isCorroborated(frames))
        }
    }

    /// Frames of mostly `0` bits emit mostly whole-bit intervals, so the most
    /// common interval is the full bit, not the half.
    func test_estimateHalfBit_whenWholeBitsDominate_returnsTheHalf() throws {
        let intervals = [Int](repeating: 20, count: 60) + [Int](repeating: 10, count: 26) + [2, 3]
        var position = 0
        let transitions = [0] + intervals.map { interval -> Int in
            position += interval
            return position
        }

        XCTAssertEqual(try XCTUnwrap(LTCDecoder.estimateHalfBitSamples(transitions: transitions)), 10)
    }

    /// The half bit at 24 fps and 48 kHz is 12.5 samples, and blurred edges spread
    /// it evenly to 11...14. Leaving out one side would read as 25 fps.
    func test_estimateHalfBit_whenEdgesBlur24fps_doesNotReadAs25() throws {
        let halves = [11, 12, 12, 12, 13, 13, 13, 14]
        let wholes = [23, 24, 24, 25, 25, 25, 25, 26, 26, 27]
        var position = 0
        let transitions = [0] + (0..<20).flatMap { _ in halves + wholes }.map { interval -> Int in
            position += interval
            return position
        }

        let halfBit = try XCTUnwrap(LTCDecoder.estimateHalfBitSamples(transitions: transitions))

        XCTAssertEqual(halfBit, 12.5, accuracy: 0.05)
        XCTAssertEqual(LTCDecoder.framesPerSecond(sampleRate: 48_000, halfBitSamples: halfBit), 24)
    }

    /// Rising and falling edges crossing the threshold a sample apart split every
    /// period in two, so the true period itself never occurs.
    func test_decode_unevenEdges_doNotDefeatDetection() {
        let sampleRate = 48_000.0
        for rate in [SMPTEFramerate.fps24, .fps25, .fps30, .fps30drop] {
            let start = tc(1, 0, 0, 0, rate)
            let clean = LTCFrameStream(startTimecode: start, sampleRate: sampleRate).samples(frameCount: 60)
            for polarity: Float in [1, -1] {
                // Every upward edge one sample late.
                var uneven = clean.map { $0 * polarity }
                for index in 1..<clean.count where clean[index] * polarity > 0 && clean[index - 1] * polarity < 0 {
                    uneven[index] = -uneven[index]
                }
                let frames = LTCDecoder.decode(samples: uneven, sampleRate: sampleRate)

                XCTAssertGreaterThanOrEqual(frames.count, 58, "\(rate) \(polarity): got \(frames.count) of 60")
                XCTAssertEqual(frames.first?.timecode.rate, rate)
            }
        }
    }
}
