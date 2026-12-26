import XCTest
@testable import OnlyCue

/// #896 — decoding grandMA2's MSC over Ethernet.
final class MSCParserTests: XCTestCase {

    private let exec108 = MSCExecutor(page: 108, number: 1)

    // MARK: - Captured from onPC

    func test_go_readsCueAndReversedExecutor() {
        XCTAssertEqual(MSCParser.parse(MSCCapture.goCue6), .go(cueThousandths: 6000, executor: exec108))
        XCTAssertEqual(MSCParser.parse(MSCCapture.goCue12Point5), .go(cueThousandths: 12500, executor: exec108))
    }

    func test_otherCommands_areReportedByCommandByte() {
        XCTAssertEqual(MSCParser.parse(MSCCapture.pause), .other(command: 0x02))
        XCTAssertEqual(MSCParser.parse(MSCCapture.off), .other(command: 0x0A))
        // Set carries binary data, which must not be read as a cue.
        XCTAssertEqual(MSCParser.parse(MSCCapture.set), .other(command: 0x06))
    }

    // MARK: - Variants from the manual

    func test_timedGo_skipsTheFadeTime() {
        // The last time byte is also the ASCII digit "1".
        let data: [UInt8] = [0, 0, 5, 0, 0x31] + MSCPack.fields("7.000", "1.108")
        XCTAssertEqual(MSCParser.parse(MSCPack.command(0x04, data)), .go(cueThousandths: 7000, executor: exec108))
    }

    func test_executorAndPageAsSeparateFields() {
        XCTAssertEqual(
            MSCParser.parse(MSCPack.command(0x01, MSCPack.fields("7.000", "1", "108"))),
            .go(cueThousandths: 7000, executor: exec108)
        )
    }

    func test_withoutAPage_thereIsNoExecutor() {
        let noExecutor = MSCMessage.go(cueThousandths: 7000, executor: nil)
        XCTAssertEqual(MSCParser.parse(MSCPack.command(0x01, MSCPack.fields("7.000"))), noExecutor)
        XCTAssertEqual(MSCParser.parse(MSCPack.command(0x01, MSCPack.fields("7.000", "1"))), noExecutor)
    }

    func test_cueDecimals_areThousandths() {
        for (text, expected) in [("7", 7000), ("7.5", 7500), ("7.05", 7050), ("7.005", 7005), ("9999.999", 9_999_999)] {
            XCTAssertEqual(
                MSCParser.parse(MSCPack.command(0x01, MSCPack.fields(text, "1.108"))),
                .go(cueThousandths: expected, executor: exec108),
                text
            )
        }
    }

    // MARK: - Tolerated

    func test_everyDeviceAndFormat_isAccepted() {
        for (device, format) in [(0x00, 0x01), (0x05, 0x7F), (0x7F, 0x01), (0x70, 0x02)] as [(UInt8, UInt8)] {
            let sysEx = MSCPack.sysEx(device: device, format: format, command: 0x01, MSCPack.fields("6.000", "1.108"))
            XCTAssertEqual(
                MSCParser.parse(MSCPack.datagram(sysEx: sysEx)),
                .go(cueThousandths: 6000, executor: exec108),
                "device \(device), format \(format)"
            )
        }
    }

    /// The manual's own examples are one byte off.
    func test_wrongLengthField_isIgnored() {
        let sysEx = MSCPack.sysEx(command: 0x01, MSCPack.fields("6.000", "1.108"))
        for length in [0, 29, 31, 4_000_000_000] {
            XCTAssertEqual(
                MSCParser.parse(MSCPack.datagram(sysEx: sysEx, declaredLength: length)),
                .go(cueThousandths: 6000, executor: exec108)
            )
        }
    }

    func test_dataSlice_parsesLikeACopy() {
        let slice = (Data([1, 2, 3]) + MSCCapture.goCue6).dropFirst(3)
        XCTAssertEqual(MSCParser.parse(slice), .go(cueThousandths: 6000, executor: exec108))
    }

    // MARK: - Rejected

    func test_everyTruncation_isRejected() {
        for count in 0..<MSCCapture.goCue12Point5.count {
            XCTAssertNil(MSCParser.parse(MSCCapture.goCue12Point5.prefix(count)), "\(count) bytes")
        }
    }

    func test_foreignTraffic_isRejected() {
        var wrongHeader = MSCCapture.goCue6
        wrongHeader[0] = 0x48
        XCTAssertNil(MSCParser.parse(wrongHeader))
        // Same framing, but MIDI Machine Control (sub-ID 06) rather than MSC.
        XCTAssertNil(MSCParser.parse(MSCPack.datagram(sysEx: [0xF0, 0x7F, 0x7F, 0x06, 0x7F, 0x01, 0x36, 0xF7])))
        // Not a real-time universal SysEx.
        XCTAssertNil(MSCParser.parse(MSCPack.datagram(sysEx: [0xF0, 0x7E, 0x7F, 0x02, 0x7F, 0x01, 0x36, 0xF7])))
    }

    func test_badCueText_isRejected() {
        for text in ["", ".", "7.", ".5", "7.0005", "7.5.1", "-7", "+7", " 7", "7a", "7e1", "10000", "٧"] {
            XCTAssertNil(MSCParser.parse(MSCPack.command(0x01, MSCPack.fields(text, "1.108"))), "\"\(text)\"")
        }
    }

    func test_badExecutorText_isRejected() {
        for text in ["", ".", "1.", ".108", "0.108", "1.0", "1.108.2", "a.108", "1.99999"] {
            XCTAssertNil(MSCParser.parse(MSCPack.command(0x01, MSCPack.fields("7.000", text))), "\"\(text)\"")
        }
        XCTAssertNil(MSCParser.parse(MSCPack.command(0x01, MSCPack.fields("7.000", "1", "108", "2"))))
    }

    func test_timedGoWithoutACue_isRejected() {
        XCTAssertNil(MSCParser.parse(MSCPack.command(0x04, [0, 0, 5])))
        XCTAssertNil(MSCParser.parse(MSCPack.command(0x04, [0, 0, 5, 0, 0])))
    }
}
