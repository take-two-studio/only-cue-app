import Foundation
@testable import OnlyCue

// The inputs of `golden/ma2-msc-v1.json` (#896). Datagrams are captured from
// onPC or assembled byte by byte by `MSCPack`; decision cases name songs by a
// short key so the C# mirror needs no UUIDs.

struct MA2MSCParseCase {
    let name: String
    let datagram: Data

    init(_ name: String, _ datagram: Data) {
        self.name = name
        self.datagram = datagram
    }

    static let all: [Self] = captured + variants + rejected

    private static let captured: [Self] = [
        Self("captured go", MSCCapture.goCue6),
        Self("captured go with a decimal cue", MSCCapture.goCue12Point5),
        Self("captured pause", MSCCapture.pause),
        Self("captured set", MSCCapture.set),
        Self("captured off", MSCCapture.off)
    ]

    private static func go(_ name: String, _ fields: [UInt8]) -> Self {
        Self(name, MSCPack.command(0x01, fields))
    }

    private static let variants: [Self] = [
        Self("timed go", MSCPack.command(0x04, [0, 0, 5, 0, 0x31] + MSCPack.fields("7.000", "1.108"))),
        go("executor and page as separate fields", MSCPack.fields("7.000", "1", "108")),
        go("no executor", MSCPack.fields("7.000")),
        go("executor without a page", MSCPack.fields("7.000", "1")),
        go("whole cue", MSCPack.fields("7", "1.108")),
        go("one decimal", MSCPack.fields("7.5", "1.108")),
        go("two decimals", MSCPack.fields("7.05", "1.108")),
        go("largest cue", MSCPack.fields("9999.999", "1.108")),
        go("cue zero", MSCPack.fields("0.000", "1.108")),
        Self("another device and format", MSCPack.datagram(
            sysEx: MSCPack.sysEx(device: 0x05, format: 0x01, command: 0x01, MSCPack.fields("6.000", "1.108"))
        )),
        Self("wrong length field", MSCPack.datagram(
            sysEx: MSCPack.sysEx(command: 0x01, MSCPack.fields("6.000", "1.108")), declaredLength: 31
        )),
        Self("bytes after the end marker", MSCCapture.goCue6 + Data([0, 0xF7]))
    ]

    /// The captured Go for cue 6 with one byte changed.
    private static func replacing(_ offset: Int, with byte: UInt8) -> Data {
        var data = MSCCapture.goCue6
        data[offset] = byte
        return data
    }

    private static let rejected: [Self] = [
        Self("empty", Data()),
        Self("header only", Data(MSCPack.header)),
        Self("no end marker", MSCCapture.goCue6.dropLast()),
        Self("wrong first header byte", replacing(0, with: 0x48)),
        Self("wrong last header byte", replacing(7, with: 0x01)),
        Self("no SysEx start", replacing(12, with: 0x70)),
        Self("not real-time SysEx", replacing(13, with: 0x7E)),
        Self("not MSC", MSCPack.datagram(sysEx: [0xF0, 0x7F, 0x7F, 0x06, 0x7F, 0x01, 0x36, 0xF7])),
        Self("timed go without a cue", MSCPack.command(0x04, [0, 0, 5])),
        go("empty cue", []),
        go("four decimals", MSCPack.fields("7.0005", "1.108")),
        go("trailing point", MSCPack.fields("7.", "1.108")),
        go("signed cue", MSCPack.fields("+7", "1.108")),
        go("five-digit cue", MSCPack.fields("10000", "1.108")),
        go("non-ASCII digit", MSCPack.fields("٧", "1.108")),
        go("executor zero", MSCPack.fields("7.000", "0.108")),
        go("page zero", MSCPack.fields("7.000", "1.0")),
        go("empty executor", MSCPack.fields("7.000", "")),
        go("too many fields", MSCPack.fields("7.000", "1", "108", "2"))
    ]
}

struct MA2FollowCase {
    let name: String
    let songs: [MA2MSCGoldenVector.Song]
    var active: String?
    var isPlaying = false
    var position: Double = 0
    var framerate: SMPTEFramerate = .fps30
    let datagram: Data

    private typealias Song = MA2MSCGoldenVector.Song

    private static func song(
        _ id: String,
        page: Int?,
        exec: Int = 1,
        startFrames: Int = 0,
        _ cues: [(number: Double?, time: Double)]
    ) -> Song {
        Song(
            id: id,
            page: page,
            executor: page == nil ? nil : exec,
            startTimecodeFrames: startFrames,
            cues: cues.map { .init(number: $0.number.map { GoldenDouble($0) }, time: GoldenDouble($0.time)) }
        )
    }

    private static func go(_ cue: String, page: Int, exec: Int = 1) -> Data {
        MSCPack.command(0x01, MSCPack.fields(cue, "\(exec).\(page)"))
    }

    private static let twoSongs = [
        song("A", page: 101, [(1, 10), (12.5, 9)]),
        song("B", page: 102, [(1, 10), (1.001, 20), (12.5, 40)])
    ]
    private static let shared = [
        song("A", page: 1, [(1, 10)]), song("B", page: 1, [(1, 20)]), song("C", page: 2, [(1, 30)])
    ]
    private static let samePage = [
        song("A", page: 101, [(1, 10)]), song("B", page: 101, exec: 2, [(1, 20)])
    ]

    /// A starts at timecode zero, B one hour in.
    private static func hourApart(_ framerate: SMPTEFramerate) -> [Song] {
        [
            song("A", page: 101, [(1, 10)]),
            song("B", page: 102, startFrames: 3600 * framerate.framesPerSecond, [(1, 10)])
        ]
    }

    /// The playing song, A, starts one hour in.
    private static let playingFromOneHour = [
        song("A", page: 101, startFrames: 3600 * 30, [(1, 10)]),
        song("B", page: 102, startFrames: 3600 * 30, [(1, 10)]),
        song("C", page: 103, [(1, 10)])
    ]

    static let all: [Self] = matching + echoes

    private static let matching: [Self] = [
        Self(name: "active song", songs: twoSongs, active: "B", datagram: go("12.500", page: 102)),
        Self(name: "switches song", songs: twoSongs, active: "A", datagram: go("12.500", page: 102)),
        Self(name: "no active song", songs: twoSongs, datagram: go("12.500", page: 102)),
        Self(name: "inexact binary cue number", songs: twoSongs, active: "B", datagram: go("1.001", page: 102)),
        Self(name: "same page, another executor", songs: samePage, active: "A", datagram: go("1.000", page: 101, exec: 2)),
        Self(name: "not a go", songs: twoSongs, active: "A", datagram: MSCCapture.pause),
        Self(name: "no executor", songs: twoSongs, active: "A", datagram: MSCPack.command(0x01, MSCPack.fields("1.000"))),
        Self(name: "no song on the executor", songs: twoSongs, active: "A", datagram: go("1.000", page: 103)),
        Self(name: "song never pushed", songs: [song("A", page: nil, [(1, 10)])], active: "A", datagram: go("1.000", page: 101)),
        Self(name: "no such cue", songs: twoSongs, active: "A", datagram: go("2.000", page: 101)),
        Self(
            name: "cue zero never matches",
            songs: [song("A", page: 101, [(nil, 5), (0, 6)])],
            active: "A",
            datagram: go("0.000", page: 101)
        ),
        Self(name: "shared executor, active song on it", songs: shared, active: "B", datagram: go("1.000", page: 1)),
        Self(name: "shared executor, active song elsewhere", songs: shared, active: "C", datagram: go("1.000", page: 1))
    ]

    private static func playing(
        _ name: String,
        at position: Double,
        songs: [Song] = twoSongs,
        framerate: SMPTEFramerate = .fps30,
        page: Int = 101
    ) -> Self {
        Self(
            name: name,
            songs: songs,
            active: "A",
            isPlaying: true,
            position: position,
            framerate: framerate,
            datagram: go("1.000", page: page)
        )
    }

    private static let echoes: [Self] = [
        playing("echo just after the cue", at: 10.07),
        playing("echo window, last instant", at: 10.5),
        playing("echo window, first instant", at: 9.5),
        playing("past the echo window", at: 10.51),
        playing("before the echo window", at: 9.49),
        playing("another song's cue at the same timecode", at: 10.07, page: 102),
        playing("another song's cue an hour away", at: 10.07, songs: hourApart(.fps25), framerate: .fps25, page: 102),
        playing("start timecode at 24 fps", at: 3610, songs: hourApart(.fps24), framerate: .fps24, page: 102),
        playing("start timecode at 25 fps", at: 3610, songs: hourApart(.fps25), framerate: .fps25, page: 102),
        playing("start timecode at 30 fps drop-frame", at: 3610, songs: hourApart(.fps30drop), framerate: .fps30drop, page: 102),
        playing("both songs start an hour in", at: 10.07, songs: playingFromOneHour, page: 102),
        playing("only the playing song starts an hour in", at: 10.07, songs: playingFromOneHour, page: 103),
        Self(name: "paused on the cue", songs: twoSongs, active: "A", position: 10, datagram: go("1.000", page: 101))
    ]
}
