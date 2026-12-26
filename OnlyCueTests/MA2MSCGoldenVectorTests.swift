import XCTest
@testable import OnlyCue

// The cross-platform contract for Follow MA2 (#896): decoding grandMA2's MSC and
// deciding which cue to follow. macOS is the source of truth; the C# mirror
// (#899) must reproduce every case.

struct MA2MSCGoldenVector: Codable, Equatable {
    let contract: String
    let version: Int
    let note: String
    let parse: [Parse]
    let decide: [Decide]

    struct Parse: Codable, Equatable {
        let name: String
        let datagram: String
        /// Absent when the datagram must be rejected.
        let message: Message?
    }

    struct Message: Codable, Equatable {
        let kind: String
        var cueThousandths: Int?
        var page: Int?
        var executor: Int?
        var command: Int?
    }

    struct Song: Codable, Equatable {
        let id: String
        let page: Int?
        let executor: Int?
        let startTimecodeFrames: Int
        let cues: [SongCue]
    }

    struct SongCue: Codable, Equatable {
        let number: GoldenDouble?
        let time: GoldenDouble
    }

    struct Decide: Codable, Equatable {
        let name: String
        let songs: [Song]
        let active: String?
        let isPlaying: Bool
        let position: GoldenDouble
        let framerate: String
        let datagram: String
        let outcome: Outcome
    }

    /// `song` and `time` for a seek, `ignored` for a reason. Never both.
    struct Outcome: Codable, Equatable {
        var song: String?
        var time: GoldenDouble?
        var ignored: String?
    }
}

enum MA2MSCGolden {

    private static func message(_ message: MSCMessage) -> MA2MSCGoldenVector.Message {
        switch message {
        case .go(let cue, let executor):
            .init(kind: "go", cueThousandths: cue, page: executor?.page, executor: executor?.number)
        case .other(let command):
            .init(kind: "other", command: Int(command))
        }
    }

    private static func item(_ song: MA2MSCGoldenVector.Song) -> MediaItem {
        var item = MediaItem(
            id: UUID(),
            media: MediaReference(displayName: song.id, kind: .audio, duration: 100, bookmarkData: Data([1])),
            cues: song.cues.map {
                Cue(
                    id: UUID(),
                    typeID: UUID(),
                    cueNumber: $0.number?.value,
                    name: "",
                    time: $0.time.value,
                    notes: "",
                    fadeTime: .zero
                )
            },
            startTimecodeFrames: song.startTimecodeFrames
        )
        if let page = song.page, let executor = song.executor {
            item.ma2PushTarget = MA2PushTarget(
                sequenceSlot: 1,
                timecodeSlot: 1,
                executorPage: page,
                executorNumber: executor,
                timecodeCommand: .goto,
                includedTypeIDs: []
            )
        }
        return item
    }

    private static func decide(_ fixture: MA2FollowCase) throws -> MA2MSCGoldenVector.Decide {
        let items = fixture.songs.map(item)
        let parsed = try XCTUnwrap(MSCParser.parse(fixture.datagram), fixture.name)
        let decision = MA2FollowDecision.decide(parsed, in: .init(
            items: items,
            activeItemID: items.first { $0.media.displayName == fixture.active }?.id,
            isPlaying: fixture.isPlaying,
            position: fixture.position,
            framerate: fixture.framerate
        ))
        let outcome: MA2MSCGoldenVector.Outcome = switch decision {
        case .seekAndPlay(let itemID, let time):
            .init(song: items.first { $0.id == itemID }?.media.displayName, time: GoldenDouble(time))
        case .ignore(let reason):
            .init(ignored: reason.rawValue)
        }
        return .init(
            name: fixture.name,
            songs: fixture.songs,
            active: fixture.active,
            isPlaying: fixture.isPlaying,
            position: GoldenDouble(fixture.position),
            framerate: fixture.framerate.rawValue,
            datagram: fixture.datagram.base64EncodedString(),
            outcome: outcome
        )
    }

    static func make() throws -> MA2MSCGoldenVector {
        MA2MSCGoldenVector(
            contract: "ma2-msc",
            version: 1,
            note: "macOS-generated golden vectors for Follow MA2 (MSCParser and MA2FollowDecision). "
                + "Datagrams are base64. A parse case without a message must be rejected without "
                + "throwing. To regenerate after a deliberate change, delete golden/ma2-msc-v1.json "
                + "and re-run the test suite.",
            parse: MA2MSCParseCase.all.map {
                .init(
                    name: $0.name,
                    datagram: $0.datagram.base64EncodedString(),
                    message: MSCParser.parse($0.datagram).map(message)
                )
            },
            decide: try MA2FollowCase.all.map(decide)
        )
    }

    static func encoded(_ vector: MA2MSCGoldenVector) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        return try encoder.encode(vector)
    }
}

final class MA2MSCGoldenVectorTests: XCTestCase {

    /// Drift guard + bootstrap, matching the other golden generators.
    func test_committedVectors_matchCurrentSwiftOutput() throws {
        let url = try repoRoot().appendingPathComponent("golden/ma2-msc-v1.json")
        let generated = try MA2MSCGolden.make()
        guard FileManager.default.fileExists(atPath: url.path) else {
            try MA2MSCGolden.encoded(generated).write(to: url)
            return XCTFail("golden/ma2-msc-v1.json was missing — generated it from the Swift "
                + "implementation. Review and commit it, then re-run.")
        }
        let committed = try JSONDecoder().decode(MA2MSCGoldenVector.self, from: Data(contentsOf: url))
        XCTAssertEqual(
            committed,
            generated,
            "golden/ma2-msc-v1.json drifted from the Swift implementation. If the change was "
                + "intentional, delete the file and re-run, review the diff, and update the C# mirror."
        )
    }

    func test_caseNamesAreUnique() {
        let parse = MA2MSCParseCase.all.map(\.name)
        let decide = MA2FollowCase.all.map(\.name)
        XCTAssertEqual(Set(parse).count, parse.count)
        XCTAssertEqual(Set(decide).count, decide.count)
    }

    /// Every outcome is pinned, so the mirror cannot miss a reason.
    func test_everyIgnoreReasonIsCovered() throws {
        let covered = Set(try MA2MSCGolden.make().decide.compactMap(\.outcome.ignored))
        XCTAssertEqual(covered, Set(MA2FollowDecision.IgnoreReason.allCases.map(\.rawValue)))
    }
}
