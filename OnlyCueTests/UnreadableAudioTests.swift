import AVFoundation
import XCTest
@testable import OnlyCue

/// #868 — a stereo `.mov` with a padded `chan` atom has to read like any other,
/// and audio that really cannot be read must not pass for "no LTC".
@MainActor
final class UnreadableAudioTests: XCTestCase {

    private var urls: [URL] = []

    override func tearDown() {
        urls.forEach { try? FileManager.default.removeItem(at: $0) }
        super.tearDown()
    }

    private func paddedMovie(frames: Int) async throws -> (url: URL, seconds: Double) {
        let start = try XCTUnwrap(Timecode(hours: 1, minutes: 0, seconds: 0, frames: 0, rate: .fps30))
        let ltc = LTCFrameStream(startTimecode: start, sampleRate: 48_000).samples(frameCount: frames)
        let music = ltc.indices.map { 0.25 * Float(sin(2 * .pi * 440 * Double($0) / 48_000)) }
        let url = try await PaddedChanFixture.makeMOV(left: music, right: ltc)
        urls.append(url)
        return (url, Double(ltc.count) / 48_000)
    }

    private func item(at url: URL) throws -> MediaItem {
        let media = MediaReference(
            displayName: url.lastPathComponent, kind: .audio, duration: 1, bookmarkData: try Bookmarks.create(for: url)
        )
        return MediaItem(id: UUID(), media: media, cues: [])
    }

    func test_paddedChan_autoDetectsTheRightChannel_andMeasuresTheWholeStripe() async throws {
        let movie = try await paddedMovie(frames: 60)

        let detection = try await LTCAudioReader.detectTimecodes(from: movie.url)
        XCTAssertEqual(detection?.channel, 1)

        let measured = try await LTCAudioReader.analyzeFullFile(from: movie.url, channel: 1)
        let full = try XCTUnwrap(measured)
        let track = try XCTUnwrap(
            StripedTimecodeTrack(fullFileFrames: full.frames, channel: full.channel, sampleRate: 48_000)
        )
        XCTAssertEqual(try XCTUnwrap(track.validFrom), 0, accuracy: 0.1)
        XCTAssertEqual(try XCTUnwrap(track.validUntil), movie.seconds, accuracy: 0.1)
    }

    func test_paddedChan_waveformWithoutTheLTCChannel_isTheLeftOne() async throws {
        let movie = try await paddedMovie(frames: 30)

        let lanes = try await WaveformGenerator.channelBuckets(for: AVURLAsset(url: movie.url), excludingChannel: 1)

        XCTAssertEqual(lanes.count, 1)
        // The music peaks at 0.25, the LTC near full scale.
        XCTAssertEqual(Double(lanes.first?.map(\.peak).max() ?? 0), 0.25, accuracy: 0.05)
    }

    func test_unreadableAudio_isReported_andReadAgainNextTime() async throws {
        let movie = try await paddedMovie(frames: 30)
        let audio = try Data(contentsOf: movie.url)
        try Data("not audio".utf8).write(to: movie.url)
        let clip = try item(at: movie.url)

        let failed = await MediaImporter.resolvedStripedTimecode(for: clip)
        XCTAssertNil(failed.track)
        XCTAssertTrue(failed.couldNotRead)

        try audio.write(to: movie.url)
        let read = await MediaImporter.resolvedStripedTimecode(for: clip)
        XCTAssertEqual(read.track?.ltcChannel, 1, "a failed read must not be remembered as an answer")
        XCTAssertFalse(read.couldNotRead)
    }

    func test_readableAudioWithoutLTC_isNotAReadFailure() async throws {
        let url = try SilentAudioFixture.makeWAV(duration: 1)
        urls.append(url)

        let result = await MediaImporter.resolvedStripedTimecode(for: try item(at: url))

        XCTAssertNil(result.track)
        XCTAssertFalse(result.couldNotRead)
    }

    func test_movieWithoutAudio_isNotAReadFailure() async throws {
        let url = try await VideoFixture.makeMOV(duration: 1)
        urls.append(url)

        let result = await MediaImporter.resolvedStripedTimecode(for: try item(at: url))

        XCTAssertFalse(result.couldNotRead)
    }

    func test_theCacheDoesNotRememberAFailedRead() async throws {
        let cache = StripedTimecodeCache()
        let id = UUID()
        var decodes = 0
        for _ in 0..<2 {
            do {
                _ = try await cache.track(for: id, selection: .auto) {
                    decodes += 1
                    throw AudioSampleReader.Error.readerFailed
                }
                XCTFail("the failure must reach the caller")
            } catch {}
        }
        XCTAssertEqual(decodes, 2)
    }

    func test_statusLine_saysTheAudioCouldNotBeRead() {
        func status(_ selection: LTCChannelSelection) -> String {
            LTCDetectionLabel.status(
                track: nil,
                isRemembered: false,
                selection: selection,
                filteredChannel: nil,
                channelCount: 2,
                couldNotRead: true
            )
        }
        XCTAssertEqual(status(.auto), String(localized: "Could not read the audio"))
        XCTAssertEqual(status(.channel(1)), String(localized: "Could not read the audio"))
        XCTAssertEqual(status(.none), String(localized: "No LTC"), "nothing is read once the user has said there is none")
    }
}
