import AVFoundation
import XCTest
@testable import OnlyCue

@MainActor
final class LTCAudioOutputTests: XCTestCase {

    private func format(channels: Int, sampleRate: Double = 48_000) throws -> AVAudioFormat {
        try XCTUnwrap(LTCAudioOutput.renderFormat(channelCount: channels, sampleRate: sampleRate))
    }

    func test_renderFormat_supportsNonStandardChannelCounts() throws {
        XCTAssertEqual(try format(channels: 4).channelCount, 4)
        XCTAssertEqual(try format(channels: 1).channelCount, 1)
        XCTAssertEqual(try format(channels: 8).channelCount, 8)
        XCTAssertNil(LTCAudioOutput.renderFormat(channelCount: 0, sampleRate: 48_000))
    }

    func test_mutedSamples_zerosTheLTCStreamButPreservesLength() {
        let mono: [Float] = [0.1, -0.2, 0.3, -0.4]
        XCTAssertEqual(LTCAudioOutput.mutedSamples(mono, isMuted: true), [0, 0, 0, 0])
        XCTAssertEqual(LTCAudioOutput.mutedSamples(mono, isMuted: false), mono)
    }

    func test_makeBuffer_placesSamplesOnTargetChannelAndSilencesOthers() throws {
        let mono: [Float] = [0.1, -0.2, 0.3, -0.4]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(monoSamples: mono, format: try format(channels: 4), channel: 2))
        XCTAssertEqual(Int(buffer.frameLength), mono.count)
        let channels = try XCTUnwrap(buffer.floatChannelData)
        for index in 0..<4 {
            let values = Array(UnsafeBufferPointer(start: channels[index], count: mono.count))
            XCTAssertEqual(values, index == 2 ? mono : [Float](repeating: 0, count: mono.count), "channel \(index)")
        }
    }

    func test_makeBuffer_clampsOutOfRangeChannel() throws {
        let mono: [Float] = [1, 2, 3]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(monoSamples: mono, format: try format(channels: 2), channel: 9))
        let channels = try XCTUnwrap(buffer.floatChannelData)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: channels[1], count: mono.count)), mono)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: channels[0], count: mono.count)), [0, 0, 0])
    }

    func test_makeBuffer_monoFormat_putsSamplesOnTheOnlyChannel() throws {
        let mono: [Float] = [0.5, -0.5]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(monoSamples: mono, format: try format(channels: 1), channel: 0))
        let channels = try XCTUnwrap(buffer.floatChannelData)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: channels[0], count: mono.count)), mono)
    }

    func test_makeBuffer_emptyInput_isNil() throws {
        XCTAssertNil(LTCAudioOutput.makeBuffer(monoSamples: [], format: try format(channels: 2), channel: 0))
    }

    func test_makeBufferMulti_placesEachSourceOnItsChannel() throws {
        let left: [Float] = [0.1, 0.2, 0.3, 0.4]
        let right: [Float] = [-0.1, -0.2, -0.3, -0.4]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(
            channels: [(samples: left, channel: 1), (samples: right, channel: 2)],
            format: try format(channels: 4)))
        XCTAssertEqual(Int(buffer.frameLength), 4)
        let data = try XCTUnwrap(buffer.floatChannelData)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[0], count: 4)), [Float](repeating: 0, count: 4))
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[1], count: 4)), left)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[2], count: 4)), right)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[3], count: 4)), [Float](repeating: 0, count: 4))
    }

    func test_makeBufferMulti_fansSameSamplesToMultipleChannels() throws {
        // #655 — one LTC signal written to several channels at once.
        let ltc: [Float] = [0.5, -0.5, 0.5, -0.5]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(
            channels: [(samples: ltc, channel: 0), (samples: ltc, channel: 2)],
            format: try format(channels: 4)))
        let data = try XCTUnwrap(buffer.floatChannelData)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[0], count: 4)), ltc)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[1], count: 4)), [Float](repeating: 0, count: 4))
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[2], count: 4)), ltc)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[3], count: 4)), [Float](repeating: 0, count: 4))
    }

    func test_makeBufferMulti_clampsOutOfRangeChannel() throws {
        let mono: [Float] = [1, 2]
        let buffer = try XCTUnwrap(LTCAudioOutput.makeBuffer(
            channels: [(samples: mono, channel: 9)], format: try format(channels: 2)))
        let data = try XCTUnwrap(buffer.floatChannelData)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[1], count: 2)), mono)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: data[0], count: 2)), [0, 0])
    }

    func test_makeBufferMulti_mismatchedLengths_isNil() throws {
        XCTAssertNil(LTCAudioOutput.makeBuffer(
            channels: [(samples: [1, 2, 3], channel: 0), (samples: [1, 2], channel: 1)],
            format: try format(channels: 2)))
    }

    func test_makeBufferMulti_emptyOrZeroLength_isNil() throws {
        XCTAssertNil(LTCAudioOutput.makeBuffer(channels: [], format: try format(channels: 2)))
        XCTAssertNil(LTCAudioOutput.makeBuffer(channels: [(samples: [], channel: 0)], format: try format(channels: 2)))
    }

    // MARK: - Program audio (#967)

    /// The device asks for thousands of samples at a time. They used to be handed
    /// over three at a time, so the music was almost silent.
    func test_programSource_playsAllTheMusic_onTheTrackChannels() throws {
        let frames = 4_096
        let ring = ProgramAudioRingBuffer(capacityFrames: 2 * frames)
        ring.push(interleavedStereo: (0..<frames).flatMap { [Float($0 + 1), -Float($0 + 1)] })

        let channels = try render(ring, frames: frames, left: [1, 3], right: [2])

        let rising = (0..<frames).map { Float($0 + 1) }
        XCTAssertEqual(channels[0], [Float](repeating: 0, count: frames), "the LTC channel")
        XCTAssertEqual(channels[1], rising)
        XCTAssertEqual(channels[2], rising.map { -$0 })
        XCTAssertEqual(channels[3], rising, "a second left channel")
    }

    func test_programSource_isSilentOnceTheMusicRunsOut() throws {
        let ring = ProgramAudioRingBuffer(capacityFrames: 512)
        ring.push(interleavedStereo: [Float](repeating: 1, count: 2 * 100))

        let channels = try render(ring, frames: 256, left: [0], right: [1])

        XCTAssertEqual(channels[0], [Float](repeating: 1, count: 100) + [Float](repeating: 0, count: 156))
    }

    /// The routing may have been made for a larger device. Music must not end up on
    /// the timecode, or the console loses it.
    func test_programChannels_neverUseAnLTCChannel() {
        assertProgramChannels([.trackLeft, .ltc, .trackLeft, .trackRight], on: 4, left: [0, 2], right: [3])
        // LTC is on the last channel there is, whether assigned or moved there.
        assertProgramChannels([.trackLeft, .ltc, .trackLeft, .trackRight], on: 2, left: [0], right: [])
        assertProgramChannels([.trackLeft, .trackRight, .ltc], on: 2, left: [0], right: [])
    }

    func test_programChannels_keepTheOnesTheDeviceHas() {
        let roles: [ChannelRole] = [.ltc, .trackLeft, .trackRight, .trackLeft, .trackRight]
        assertProgramChannels(roles, on: 3, left: [1], right: [2])
        assertProgramChannels([.ltc, .trackRight, .trackLeft], on: 2, left: [], right: [1])
        // A side that still has a channel gets no second one in place of a missing one.
        assertProgramChannels([.ltc, .trackLeft, .trackRight, .silent, .trackLeft], on: 4, left: [1], right: [2])
    }

    /// Or the song would not be heard at all: the player itself is muted.
    func test_programChannels_moveASideThatHasNoneLeft_toTheLastChannel() {
        assertProgramChannels([.ltc, .silent, .trackLeft, .trackRight], on: 2, left: [1], right: [])
        assertProgramChannels([.ltc, .trackLeft, .silent, .trackRight], on: 3, left: [1], right: [2])
    }

    private func assertProgramChannels(
        _ roles: [ChannelRole], on channelCount: Int, left: [Int], right: [Int], line: UInt = #line
    ) {
        let routing = LTCRoutingSettings(deviceUID: nil, channelRoles: roles)
        let channels = LTCAudioOutput.programChannels(routing, channelCount: channelCount)
        XCTAssertEqual(channels.left, left, "left", line: line)
        XCTAssertEqual(channels.right, right, "right", line: line)
    }

    /// Runs the source in an engine without a device, and returns what each of the
    /// device's channels gets.
    private func render(_ ring: ProgramAudioRingBuffer, frames: Int, left: [Int], right: [Int]) throws -> [[Float]] {
        let count = max(2, (left + right + [0]).reduce(0, max) + 1)
        let format = try XCTUnwrap(LTCAudioOutput.renderFormat(channelCount: count, sampleRate: 48_000))
        let engine = AVAudioEngine()
        try engine.enableManualRenderingMode(.offline, format: format, maximumFrameCount: AVAudioFrameCount(frames))
        let source = LTCAudioOutput.programSource(ring, format: format, left: left, right: right)
        engine.attach(source)
        engine.connect(source, to: engine.outputNode, format: format)
        try engine.start()
        defer { engine.stop() }
        let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frames)))
        XCTAssertEqual(try engine.renderOffline(AVAudioFrameCount(frames), to: buffer), .success)
        let data = try XCTUnwrap(buffer.floatChannelData)
        return (0..<count).map { Array(UnsafeBufferPointer(start: data[$0], count: Int(buffer.frameLength))) }
    }

    func test_buffersToSchedule_fillsTheGapToTarget() {
        XCTAssertEqual(LTCAudioOutput.buffersToSchedule(outstanding: 0, target: 5), 5)
        XCTAssertEqual(LTCAudioOutput.buffersToSchedule(outstanding: 3, target: 5), 2)
        XCTAssertEqual(LTCAudioOutput.buffersToSchedule(outstanding: 5, target: 5), 0)
    }

    func test_buffersToSchedule_neverNegative_evenIfOverfilledOrNegativeInput() {
        XCTAssertEqual(LTCAudioOutput.buffersToSchedule(outstanding: 9, target: 5), 0)
        XCTAssertEqual(LTCAudioOutput.buffersToSchedule(outstanding: -2, target: 5), 5)
    }

    func test_freshInstance_isNotRunning() {
        let output = LTCAudioOutput()
        XCTAssertFalse(output.isRunning)
        XCTAssertNil(output.lastError)
    }

    func test_stop_whenNotRunning_isHarmless() {
        let output = LTCAudioOutput()
        output.stop()
        XCTAssertFalse(output.isRunning)
    }

    func test_begin_whenNotRunning_isHarmless() {
        let output = LTCAudioOutput()
        guard let timecode = Timecode(hours: 1, minutes: 0, seconds: 0, frames: 0, rate: .fps30) else {
            return XCTFail("invalid timecode")
        }
        output.begin(at: timecode, ltcTime: 0, musicTime: 0)
        XCTAssertFalse(output.isRunning)
    }

    func test_start_withNoLTCChannel_recordsErrorAndStaysStopped() {
        let output = LTCAudioOutput()
        let routing = LTCRoutingSettings(deviceUID: nil, channelRoles: [.trackLeft, .trackRight])
        guard let timecode = Timecode(hours: 0, minutes: 0, seconds: 0, frames: 0, rate: .fps30) else {
            return XCTFail("invalid timecode")
        }
        output.start(at: timecode, routing: routing)
        XCTAssertFalse(output.isRunning)
        XCTAssertNotNil(output.lastError)
    }
}
