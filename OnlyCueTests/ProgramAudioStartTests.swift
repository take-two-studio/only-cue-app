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
}
