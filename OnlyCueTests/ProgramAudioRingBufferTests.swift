import XCTest
@testable import OnlyCue

final class ProgramAudioRingBufferTests: XCTestCase {

    func test_pushThenDrain_returnsFramesInOrder() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 8)
        ring.push(interleavedStereo: [1, 10, 2, 20, 3, 30])   // 3 frames
        XCTAssertEqual(ring.drain(frameCount: 3), [1, 10, 2, 20, 3, 30])
    }

    func test_drain_moreThanAvailable_zeroFillsTail() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 8)
        ring.push(interleavedStereo: [1, 1, 2, 2])            // 2 frames
        XCTAssertEqual(ring.drain(frameCount: 4), [1, 1, 2, 2, 0, 0, 0, 0])
    }

    func test_drain_emptyBuffer_isAllZeros() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        XCTAssertEqual(ring.drain(frameCount: 3), [Float](repeating: 0, count: 6))
    }

    func test_drain_zeroFrames_isEmpty() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        ring.push(interleavedStereo: [1, 1])
        XCTAssertEqual(ring.drain(frameCount: 0), [])
    }

    /// The music waits for LTC, which starts at the same moment (#970).
    func test_held_playsNothing_andLosesNothing() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 8, reserveFrames: 2)
        ring.hold()
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3])
        XCTAssertEqual(ring.drain(frameCount: 2, at: 0, sampleRate: 1), [0, 0, 0, 0])

        ring.release(at: 11)

        XCTAssertEqual(ring.drain(frameCount: 4, at: 2, sampleRate: 1), [Float](repeating: 0, count: 8), "too early")
        XCTAssertEqual(ring.drain(frameCount: 4, at: 10, sampleRate: 1), [0, 0, 1, 1, 2, 2, 3, 3], "from the second frame")
    }

    func test_released_forATimeThatHasPassed_playsAtOnce() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 8)
        ring.hold()
        ring.push(interleavedStereo: [1, 1])
        ring.release(at: 1)
        XCTAssertEqual(ring.drain(frameCount: 1, at: 5, sampleRate: 1), [1, 1])
    }

    func test_flush_keepsHolding() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 8)
        ring.hold()
        ring.flush()
        ring.push(interleavedStereo: [1, 1])
        XCTAssertEqual(ring.drain(frameCount: 1, at: 5, sampleRate: 1), [0, 0])
    }

    func test_wrapAround_preservesOrder() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3])      // 3 frames
        _ = ring.drain(frameCount: 2)                         // consume frames 1,2
        ring.push(interleavedStereo: [4, 4, 5, 5])            // wraps
        XCTAssertEqual(ring.drain(frameCount: 3), [3, 3, 4, 4, 5, 5])
    }

    func test_push_overCapacity_dropsOldestFrames() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 3)
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3])      // fills exactly
        ring.push(interleavedStereo: [4, 4, 5, 5])            // overflow by 2 → drop frames 1,2
        XCTAssertEqual(ring.drain(frameCount: 3), [3, 3, 4, 4, 5, 5])
    }

    func test_push_largerThanCapacity_keepsNewestFrames() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 2)
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3, 4, 4]) // 4 frames into cap-2 → keep 3,4
        XCTAssertEqual(ring.drain(frameCount: 2), [3, 3, 4, 4])
    }

    func test_flush_discardsEverything() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        ring.push(interleavedStereo: [1, 1, 2, 2])
        ring.flush()
        XCTAssertEqual(ring.drain(frameCount: 2), [0, 0, 0, 0])
    }

    func test_oddSampleCount_isIgnored() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        ring.push(interleavedStereo: [1, 1, 2])  // 2.5 frames — rejected wholesale
        XCTAssertEqual(ring.drain(frameCount: 1), [0, 0])
    }

    // MARK: - Reserve (#967)

    /// Without one, the ring runs dry at the end of every push, and the slightest
    /// difference between two devices' clocks is heard as a gap.
    func test_reserve_isHeldBackBeforeTheFirstFrame() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 16, reserveFrames: 2)
        XCTAssertEqual(ring.drain(frameCount: 2), [0, 0, 0, 0], "nothing to hold back yet")
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3, 4, 4])
        XCTAssertEqual(ring.drain(frameCount: 2), [0, 0, 0, 0], "the reserve")
        XCTAssertEqual(ring.drain(frameCount: 2), [1, 1, 2, 2])
        XCTAssertEqual(ring.drain(frameCount: 2), [3, 3, 4, 4], "the last frames are not kept")
    }

    func test_reserve_isBuiltUpAgainAfterRunningDry() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 16, reserveFrames: 2)
        ring.push(interleavedStereo: [1, 1])
        _ = ring.drain(frameCount: 2)
        XCTAssertEqual(ring.drain(frameCount: 2), [1, 1, 0, 0])
        ring.push(interleavedStereo: [2, 2, 3, 3])
        XCTAssertEqual(ring.drain(frameCount: 2), [0, 0, 0, 0])
        XCTAssertEqual(ring.drain(frameCount: 2), [2, 2, 3, 3])
    }

    /// The tap may deliver again before the device asks.
    func test_reserve_isBuiltUpAgainAfterAFlush() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 16, reserveFrames: 2)
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3])
        _ = ring.drain(frameCount: 2)
        _ = ring.drain(frameCount: 2)
        ring.flush()
        ring.push(interleavedStereo: [4, 4, 5, 5])
        XCTAssertEqual(ring.drain(frameCount: 2), [0, 0, 0, 0])
        XCTAssertEqual(ring.drain(frameCount: 2), [4, 4, 5, 5])
    }

    /// However many frames the device asks for at a time.
    func test_reserve_isNoLongerThanAsked() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 16, reserveFrames: 2)
        ring.push(interleavedStereo: [1, 1, 2, 2, 3, 3])
        XCTAssertEqual(ring.drain(frameCount: 4), [0, 0, 0, 0, 1, 1, 2, 2])
    }

    func test_emptyPush_isNoOp() {
        let ring = ProgramAudioRingBuffer(capacityFrames: 4)
        ring.push(interleavedStereo: [])
        XCTAssertEqual(ring.drain(frameCount: 1), [0, 0])
    }
}

private extension ProgramAudioRingBuffer {

    /// What `drain` hands out, as interleaved stereo.
    func drain(frameCount: Int, at time: TimeInterval = 0, sampleRate: Double = 48_000) -> [Float] {
        var out: [Float] = []
        drain(frameCount: frameCount, at: time, sampleRate: sampleRate) { frame, left, right in
            XCTAssertEqual(frame, out.count / 2)
            out += [left, right]
        }
        return out
    }
}
