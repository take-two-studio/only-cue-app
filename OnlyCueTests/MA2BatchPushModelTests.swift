import XCTest
@testable import OnlyCue

/// The MA name of each song in the batch sheet (#954).
@MainActor
final class MA2BatchPushModelTests: XCTestCase {

    private func cue(_ name: String = "", notes: String = "", typeID: UUID = UUID()) -> Cue {
        Cue(
            id: UUID(),
            typeID: typeID,
            cueNumber: nil,
            name: name,
            time: 0,
            notes: notes,
            fadeTime: FadeTime(fadeIn: 0, fadeOut: 0)
        )
    }

    private func song(
        _ name: String, cues: [Cue]? = nil, savedSlot: Int? = nil, savedName: String? = nil
    ) -> MA2BatchPushModel.SongInput {
        let saved = savedSlot.map {
            MA2PushTarget(
                sequenceSlot: $0,
                timecodeSlot: 1,
                executorPage: nil,
                executorNumber: nil,
                timecodeCommand: .goto,
                includedTypeIDs: [],
                sequenceName: savedName
            )
        }
        return .init(itemID: UUID(), name: name, cues: cues ?? [cue()], saved: saved)
    }

    private func model(_ songs: MA2BatchPushModel.SongInput...) -> MA2BatchPushModel {
        let model = MA2BatchPushModel(songs: songs, activeItemID: nil, preselect: nil)
        for index in model.rows.indices { model.rows[index].isSelected = true }
        return model
    }

    func test_row_showsTheNameThatWillBeSent() {
        let model = model(song("Rock & Roll"), song("告白氣球"))
        XCTAssertEqual(model.rows.map(\.maName), ["Rock Roll", "OnlyCue 2"])
        XCTAssertTrue(model.rows.allSatisfy { model.target(for: $0).sequenceName == nil })

        model.rows[1].slotText = "14"
        XCTAssertEqual(model.rows[1].maName, "OnlyCue 14")
    }

    func test_typedName_isCleaned_andGoesIntoTheTarget() {
        let model = model(song("告白氣球"))
        model.rows[0].maName = "Love & Balloon"
        XCTAssertEqual(model.rows[0].maName, "Love Balloon")
        XCTAssertEqual(model.target(for: model.rows[0]).sequenceName, "Love Balloon")

        model.rows[0].maName = ""
        XCTAssertEqual(model.rows[0].maName, "OnlyCue 1")
        XCTAssertNil(model.target(for: model.rows[0]).sequenceName)
    }

    func test_typingTheDefaultName_doesNotSaveIt() {
        let model = model(song("告白氣球"))
        model.rows[0].maName = "OnlyCue 1"
        model.rows[0].slotText = "9"
        XCTAssertEqual(model.rows[0].maName, "OnlyCue 9")
    }

    func test_savedName_isShown_unlessNothingOfItCanBe() {
        let model = model(
            song("晴天 Live", savedSlot: 5, savedName: "Sunny"),
            song("Sunny Day", savedSlot: 6, savedName: "晴天")
        )
        XCTAssertEqual(model.rows.map(\.maName), ["Sunny", "Sunny Day"])
    }

    func test_savedDefaultName_stillFollowsTheSlot() {
        let model = model(song("告白氣球", savedSlot: 5, savedName: "OnlyCue 5"))
        model.rows[0].slotText = "7"
        XCTAssertEqual(model.rows[0].maName, "OnlyCue 7")
        XCTAssertNil(model.target(for: model.rows[0]).sequenceName)
        XCTAssertEqual(model.nameIssues, [.noUsableName(song: "告白氣球", maName: "OnlyCue 7")])
    }

    /// Nothing tells it from a default that an older version saved, so the field says so at once.
    func test_typingTheDefaultOfAnotherSlot_showsTheDefault_ifTheSongHasNoUsableName() {
        let model = model(song("告白氣球"))
        model.rows[0].maName = "OnlyCue 7"
        XCTAssertEqual(model.rows[0].maName, "OnlyCue 1")
        XCTAssertNil(model.target(for: model.rows[0]).sequenceName)
    }

    func test_typedFallbackName_isKept() {
        let model = model(song("Live", savedSlot: 5, savedName: "OnlyCue 5"), song("Encore"))
        XCTAssertEqual(model.rows[0].maName, "OnlyCue 5")

        model.rows[1].maName = "OnlyCue 7"
        model.rows[1].slotText = "7"
        XCTAssertEqual(model.rows[1].maName, "OnlyCue 7")
        XCTAssertEqual(model.target(for: model.rows[1]).sequenceName, "OnlyCue 7")
    }

    func test_aSongReallyNamedLikeTheFallback_isNoIssue() {
        XCTAssertEqual(model(song("OnlyCue 1!")).nameIssues, [])
    }

    func test_nameIssues_countNotesThatAreNotSent() {
        let model = model(song("Named", cues: [cue(notes: "等鼓手"), cue(notes: "2 beats 後"), cue()]))
        XCTAssertEqual(model.nameIssues, [.unsentNotes(song: "Named", cueCount: 1)])
    }

    func test_nameIssues_findSharedFallbackAndUnnamed_amongTheSelectedSongs() {
        let bridge = UUID()
        let model = model(
            song("晴天 Live"),
            song("夜曲 Live"),
            song("告白氣球"),
            song("Named", cues: [cue("副歌"), cue("Verse"), cue(""), cue("橋段", typeID: bridge)])
        )
        XCTAssertEqual(model.nameIssues, [
            .sharedName(maName: "Live", songCount: 2),
            .noUsableName(song: "告白氣球", maName: "OnlyCue 3"),
            .unnamedCues(song: "Named", cueCount: 2)
        ])
        XCTAssertTrue(model.canPush)

        model.includedTypeIDs = [bridge]
        XCTAssertTrue(model.nameIssues.contains(.unnamedCues(song: "Named", cueCount: 1)))
        model.includedTypeIDs = []

        model.rows[1].maName = "Nocturne"
        model.rows[2].maName = "Balloon"
        model.rows[3].isSelected = false
        XCTAssertEqual(model.nameIssues, [])
    }
}
