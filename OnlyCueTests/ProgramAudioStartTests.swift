import XCTest
@testable import OnlyCue

/// Where the music begins in what the player hands to the tap. The numbers are
/// measured: a block without a position, then blocks that lead up to the music (#970).
final class ProgramAudioStartTests: XCTestCase {

    private struct Found {
        let block: Int
        let frame: Int
        let position: TimeInterval
    }

    /// The block and the frame in it where the music begins, and the song position there.
    private func begin(_ labels: [Double], frames: Int, rate: Double) -> Found? {
        var start = ProgramAudioStart(sampleRate: rate)
        for (index, label) in labels.enumerated() {
            if let found = start.find(position: label / rate, frames: frames) {
                return Found(block: index, frame: found.frame, position: found.position)
            }
        }
        return nil
    }

    private func assertBegins(
        _ labels: [Double], frames: Int, rate: Double, block: Int, frame: Int, at position: Double = 0, line: UInt = #line
    ) {
        let found = begin(labels, frames: frames, rate: rate)
        XCTAssertEqual(found?.block, block, "block", line: line)
        XCTAssertEqual(found?.frame, frame, "frame", line: line)
        XCTAssertEqual(found?.position ?? .nan, position, accuracy: 0.0001, "position", line: line)
    }

    func test_find_atEachSampleRate() {
        assertBegins([.nan, -4_096, -2_199, -302], frames: 1_897, rate: 22_050, block: 2, frame: 151)
        assertBegins([.nan, -8_192, -4_413, -634], frames: 3_779, rate: 44_100, block: 2, frame: 317)
        assertBegins([.nan, -8_192, -4_096, 0], frames: 4_096, rate: 48_000, block: 2, frame: 0)
        assertBegins([.nan, -16_384, -8_176, 32], frames: 8_208, rate: 96_000, block: 1, frame: 8_192)
        assertBegins([.nan, -16_384, 16], frames: 16_400, rate: 192_000, block: 1, frame: 8_192)
    }

    func test_find_whenPlayingFromTheMiddle() {
        let from = 0.7 * 48_000
        assertBegins([.nan, from - 8_192, from - 4_096, from], frames: 4_096, rate: 48_000, block: 2, frame: 0, at: 0.7)
    }

    /// Sound from before a jump can come first.
    func test_find_ignoresWhatIsLeftFromBefore() {
        assertBegins([69_969, .nan, -8_192, -4_096, 0], frames: 4_096, rate: 48_000, block: 3, frame: 0)
    }

    /// Or LTC would wait forever should a system hand out the blocks differently.
    func test_find_withoutTheBlockThatHasNoPosition_beginsAfterASecond() {
        let labels = (0..<20).map { Double($0 * 4_096) }
        let found = begin(labels, frames: 4_096, rate: 48_000)
        XCTAssertEqual(found?.block, 12)
        XCTAssertEqual(found?.frame, 0)
    }

    /// The labels measured for jumps during playback, in seconds; the music must be found
    /// in the same block and at the same position as it was measured there (#985).
    func test_find_afterAJump() {
        // 48 kHz: 1.9470 was playing, and the song went to 4.65.
        assertJump([1.8617, 1.9470, 4.6500, 4.5433, 4.6287, 4.7140], frames: 4_096, rate: 48_000, block: 4, frame: 0, at: 4.7140)
        assertJump([5.7380, 5.8233, 4.5500, 4.4433, 4.5287], frames: 4_096, rate: 48_000, block: 4, frame: 0, at: 4.6140)
        // A jump of 0.3 s looks almost like going on.
        assertJump([5.6380, 5.7233, 5.7333, 5.6267, 5.7120], frames: 4_096, rate: 48_000, block: 4, frame: 0, at: 5.7973)
        assertJump([1.8706, 1.9563, 4.6333, 4.5100, 4.5957], frames: 3_779, rate: 44_100, block: 4, frame: 317, at: 4.6958)
        // The target can come twice.
        assertJump([5.7241, 5.8098, 4.5167, 4.5167, 4.3934, 4.4791], frames: 3_779, rate: 44_100, block: 5, frame: 317, at: 4.5792)
        // Two jumps in a row: only the second is heard.
        assertJump([6.8214, 6.9067, 2.0, 2.0640, 1.0, 0.8933, 0.9787], frames: 4_096, rate: 48_000, block: 6, frame: 0, at: 1.0640)
    }

    func test_whileTheSongGoesOn_nothingIsFoundAgain() {
        var start = ProgramAudioStart(sampleRate: 48_000)
        _ = start.find(position: .nan, frames: 4_096)
        var founds = 0
        for block in 0..<500 where start.find(position: Double(block * 4_096 - 8_192) / 48_000, frames: 4_096) != nil { founds += 1 }
        XCTAssertEqual(founds, 1)
        XCTAssertTrue(start.isFound)
    }

    /// As `assertBegins`, for a tap that has already found the music once.
    private func assertJump(
        _ labels: [Double], frames: Int, rate: Double, block: Int, frame: Int, at position: Double, line: UInt = #line
    ) {
        var start = ProgramAudioStart(sampleRate: rate)
        let step = Double(frames) / rate
        let before = [.nan] + (1...4).reversed().map { labels[0] - Double($0) * step }
        before.forEach { _ = start.find(position: $0, frames: frames) }
        XCTAssertTrue(start.isFound, line: line)
        for (index, label) in labels.enumerated() {
            guard let found = start.find(position: label, frames: frames) else { continue }
            XCTAssertEqual(index, block, "block", line: line)
            XCTAssertEqual(found.frame, frame, "frame", line: line)
            return XCTAssertEqual(found.position, position, accuracy: 0.0005, "position", line: line)
        }
        XCTFail("not found", line: line)
    }
}
