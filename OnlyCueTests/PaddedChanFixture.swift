import AVFoundation
import XCTest

/// A stereo 16-bit `.mov` whose `chan` atom is longer than its contents, like a
/// ProRes delivery whose LTC could not be read (#868): 64 bytes, the Stereo tag,
/// no channel descriptions and 40 bytes of zero padding.
enum PaddedChanFixture {

    static let sampleRate = 48_000

    static func makeMOV(left: [Float], right: [Float]) async throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".mov")
        try await writeStereo(left: left, right: right, to: url)
        try insertPaddedChan(into: url)
        return url
    }

    private static func writeStereo(left: [Float], right: [Float], to url: URL) async throws {
        var layout = AudioChannelLayout()
        layout.mChannelLayoutTag = kAudioChannelLayoutTag_Stereo
        let writer = try AVAssetWriter(outputURL: url, fileType: .mov)
        let input = AVAssetWriterInput(mediaType: .audio, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM,
            AVSampleRateKey: sampleRate,
            AVNumberOfChannelsKey: 2,
            AVLinearPCMBitDepthKey: 16,
            AVLinearPCMIsFloatKey: false,
            AVLinearPCMIsBigEndianKey: false,
            AVLinearPCMIsNonInterleaved: false,
            AVChannelLayoutKey: Data(bytes: &layout, count: MemoryLayout<AudioChannelLayout>.size)
        ])
        writer.add(input)
        writer.startWriting()
        writer.startSession(atSourceTime: .zero)
        XCTAssertTrue(input.append(try sampleBuffer(left: left, right: right)))
        input.markAsFinished()
        await writer.finishWriting()
        XCTAssertEqual(writer.status, .completed)
    }

    private static func sampleBuffer(left: [Float], right: [Float]) throws -> CMSampleBuffer {
        let pcm = zip(left, right).flatMap { [Int16($0 * 32_767), Int16($1 * 32_767)] }
        let length = pcm.count * MemoryLayout<Int16>.size
        var block: CMBlockBuffer?
        CMBlockBufferCreateWithMemoryBlock(
            allocator: nil,
            memoryBlock: nil,
            blockLength: length,
            blockAllocator: nil,
            customBlockSource: nil,
            offsetToData: 0,
            dataLength: length,
            flags: 0,
            blockBufferOut: &block
        )
        let data = try XCTUnwrap(block)
        try pcm.withUnsafeBytes {
            _ = CMBlockBufferReplaceDataBytes(
                with: try XCTUnwrap($0.baseAddress), blockBuffer: data, offsetIntoDestination: 0, dataLength: length
            )
        }
        var sample: CMSampleBuffer?
        CMAudioSampleBufferCreateReadyWithPacketDescriptions(
            allocator: nil,
            dataBuffer: data,
            formatDescription: try stereoFormat(),
            sampleCount: pcm.count / 2,
            presentationTimeStamp: .zero,
            packetDescriptions: nil,
            sampleBufferOut: &sample
        )
        return try XCTUnwrap(sample)
    }

    private static func stereoFormat() throws -> CMFormatDescription {
        var description = AudioStreamBasicDescription(
            mSampleRate: Double(sampleRate),
            mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked,
            mBytesPerPacket: 4,
            mFramesPerPacket: 1,
            mBytesPerFrame: 4,
            mChannelsPerFrame: 2,
            mBitsPerChannel: 16,
            mReserved: 0
        )
        var format: CMFormatDescription?
        CMAudioFormatDescriptionCreate(
            allocator: nil,
            asbd: &description,
            layoutSize: 0,
            layout: nil,
            magicCookieSize: 0,
            magicCookie: nil,
            extensions: nil,
            formatDescriptionOut: &format
        )
        return try XCTUnwrap(format)
    }

    /// Appends the atom to the sound description and grows every atom around it.
    /// `moov` comes after `mdat` here, so no sample offset moves.
    private static func insertPaddedChan(into url: URL) throws {
        var file = try Data(contentsOf: url)
        var enclosing: [Int] = []
        var start = 0
        var end = file.count
        for type in ["moov", "trak", "mdia", "minf", "stbl", "stsd"] {
            let atom = try XCTUnwrap(offset(of: type, in: file, from: start, to: end), "no \(type) atom")
            enclosing.append(atom)
            end = atom + int32(in: file, at: atom)
            start = atom + (type == "stsd" ? 16 : 8)
        }
        let soundDescription = start
        enclosing.append(soundDescription)
        let insertion = soundDescription + int32(in: file, at: soundDescription)

        let size = 64
        let stereoTag = 0x65_0002
        var chan = bytes(size) + Data("chan".utf8) + bytes(0) + bytes(stereoTag)
        chan.append(Data(count: size - chan.count))
        for atom in enclosing {
            file.replaceSubrange(atom..<atom + 4, with: bytes(int32(in: file, at: atom) + size))
        }
        file.insert(contentsOf: chan, at: insertion)
        try file.write(to: url)
    }

    private static func offset(of type: String, in file: Data, from start: Int, to end: Int) -> Int? {
        var atom = start
        while atom + 8 <= end {
            if file[atom + 4..<atom + 8] == Data(type.utf8) { return atom }
            let size = int32(in: file, at: atom)
            guard size >= 8 else { return nil }
            atom += size
        }
        return nil
    }

    private static func int32(in file: Data, at offset: Int) -> Int {
        file[offset..<offset + 4].reduce(0) { $0 << 8 | Int($1) }
    }

    private static func bytes(_ value: Int) -> Data {
        Data((0..<4).map { UInt8(truncatingIfNeeded: value >> (24 - 8 * $0)) })
    }
}
