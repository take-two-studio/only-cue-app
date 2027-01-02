import XCTest
@testable import OnlyCue

/// Every push and the plugin export send only names that grandMA2 accepts and shows,
/// and leave the names in the project alone (#954).
@MainActor
final class MA2SentNamesTests: XCTestCase {

    private func cue(_ number: Double, _ name: String, notes: String = "") -> Cue {
        Cue(
            id: UUID(),
            typeID: UUID(),
            cueNumber: number,
            name: name,
            time: number,
            notes: notes,
            fadeTime: FadeTime(fadeIn: 0, fadeOut: 0)
        )
    }

    private func item(_ name: String, cues: [Cue]) -> MediaItem {
        MediaItem(
            id: UUID(),
            media: MediaReference(displayName: "x.wav", kind: .audio, duration: 60, bookmarkData: Data([0x00])),
            cues: cues,
            alternateName: name
        )
    }

    private func target(slot: Int = 18, name: String? = nil) -> MA2PushTarget {
        MA2PushTarget(
            sequenceSlot: slot,
            timecodeSlot: 3,
            executorPage: nil,
            executorNumber: nil,
            timecodeCommand: .goto,
            includedTypeIDs: [],
            sequenceName: name
        )
    }

    private func bundle(_ song: String, slot: Int) throws -> MA2PluginBundle {
        let outcome = MA2PushRequestBuilder.pluginOutcome(
            item: item(song, cues: [cue(1, "")]), target: target(slot: slot), framerate: .fps30, datetime: "d"
        )
        guard case .ready(let bundle) = outcome else { throw CocoaError(.featureUnsupported) }
        return bundle
    }

    func test_everyPushPath_sendsOnlyAcceptedNames() throws {
        let song = item("Rock & Roll 夜曲", cues: [cue(1, "副歌", notes: "等鼓手"), cue(2, "Drop & go", notes: "a|b")])
        let document = CueListDocument()
        document.model.items = [song]

        for (saved, label) in [(nil, "Rock Roll"), ("晴天", "Rock Roll"), ("Night & Day", "Night Day")] {
            let target = target(name: saved)
            guard case .ready(let single) = MA2PushRequestBuilder.commandOutcome(item: song, target: target, framerate: .fps30),
                  case .ready(let plan) = MA2PushRequestBuilder.outcome(
                    item: song, target: target, framerate: .fps30, showfile: "s", datetime: "d"
                  ) else { return XCTFail("expected ready") }
            let batch = MA2BatchPushPlan.build(
                [.init(itemID: song.id, target: target)], document: document, undoManager: nil, framerate: .fps30
            )

            XCTAssertEqual(batch.first?.commands, single)
            XCTAssertTrue(single.contains("Label Sequence 18 \"\(label)\""), "\(single)")
            XCTAssertTrue(single.contains("Store Sequence 18 Cue 1 \"\" /nc"))
            XCTAssertTrue(single.contains("Store Sequence 18 Cue 2 \"Drop & go\" /nc"))
            XCTAssertFalse(single.contains { $0.hasPrefix("Assign Sequence 18 Cue 1 /info") })
            XCTAssertTrue(single.contains("Assign Sequence 18 Cue 2 /info=\"a b\""))

            XCTAssertTrue(plan.commands.contains("Label Timecode 3 \"\(label) TC\""))
            let xml = plan.sequenceUpload.xml + plan.timecodeUpload.xml
            XCTAssertTrue(xml.unicodeScalars.allSatisfy(\.isASCII))
        }

        let kept = document.model.items[0]
        XCTAssertEqual(kept.resolvedName, "Rock & Roll 夜曲")
        XCTAssertEqual(kept.cues.map(\.name), ["副歌", "Drop & go"])
        XCTAssertEqual(kept.cues.map(\.notes), ["等鼓手", "a|b"])
    }

    func test_plugins_ofDifferentSlots_areDifferentFiles() throws {
        let songs = ["夜曲 Live", "晴天 Live", "Live 2", "A/B", "A:B", "告白氣球", "OnlyCue 6"]
        let files = try songs.enumerated().map { try bundle($1, slot: $0 + 1).luaFilename }
        XCTAssertEqual(files[0], "OnlyCue_Live 1_PLUGIN.lua")
        XCTAssertEqual(Set(files).count, files.count, "\(files)")
    }
}
