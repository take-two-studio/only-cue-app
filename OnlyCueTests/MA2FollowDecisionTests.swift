import XCTest
@testable import OnlyCue

/// #896 — which cue, if any, a console message moves OnlyCue to.
final class MA2FollowDecisionTests: XCTestCase {

    private func cue(_ number: Double?, at time: TimeInterval) -> Cue {
        Cue(id: UUID(), typeID: UUID(), cueNumber: number, name: "c", time: time, notes: "", fadeTime: .zero)
    }

    private func song(page: Int?, exec: Int = 1, startFrames: Int = 0, _ cues: [Cue]) -> MediaItem {
        var item = MediaItem(
            id: UUID(),
            media: MediaReference(displayName: "x.wav", kind: .audio, duration: 100, bookmarkData: Data([1])),
            cues: cues,
            startTimecodeFrames: startFrames
        )
        if let page {
            item.ma2PushTarget = MA2PushTarget(
                sequenceSlot: 1,
                timecodeSlot: 1,
                executorPage: page,
                executorNumber: exec,
                timecodeCommand: .goto,
                includedTypeIDs: []
            )
        }
        return item
    }

    private func go(_ cue: Int, page: Int, exec: Int = 1) -> MSCMessage {
        .go(cueThousandths: cue, executor: MSCExecutor(page: page, number: exec))
    }

    private func decide(
        _ message: MSCMessage,
        _ items: [MediaItem],
        active: MediaItem?,
        playingAt position: TimeInterval? = nil,
        pausedAt pausedPosition: TimeInterval = 0,
        framerate: SMPTEFramerate = .fps30
    ) -> MA2FollowDecision {
        MA2FollowDecision.decide(message, in: .init(
            items: items,
            activeItemID: active?.id,
            isPlaying: position != nil,
            position: position ?? pausedPosition,
            framerate: framerate
        ))
    }

    // MARK: - Matching

    func test_go_seeksToTheCueInTheSongOnThatExecutor() {
        let first = song(page: 101, [cue(12.5, at: 9)])
        let second = song(page: 108, [cue(12, at: 30), cue(12.5, at: 40)])
        XCTAssertEqual(decide(go(12500, page: 108), [first, second], active: second),
                       .seekAndPlay(itemID: second.id, time: 40))
        // Switches song.
        XCTAssertEqual(decide(go(12500, page: 108), [first, second], active: first),
                       .seekAndPlay(itemID: second.id, time: 40))
        XCTAssertEqual(decide(go(12500, page: 108), [first, second], active: nil),
                       .seekAndPlay(itemID: second.id, time: 40))
    }

    func test_songsOnTheSamePage_areToldApartByExecutor() {
        let first = song(page: 101, exec: 1, [cue(1, at: 10)])
        let second = song(page: 101, exec: 2, [cue(1, at: 20)])
        XCTAssertEqual(decide(go(1000, page: 101, exec: 2), [first, second], active: first),
                       .seekAndPlay(itemID: second.id, time: 20))
        XCTAssertEqual(decide(go(1000, page: 101, exec: 3), [first, second], active: first), .ignore(.noSong))
    }

    /// 1.001 * 1000 is 1000.9999999999999 in binary.
    func test_cueNumbers_matchInThousandths() {
        let item = song(page: 108, [cue(1, at: 5), cue(1.001, at: 6)])
        XCTAssertEqual(decide(go(1000, page: 108), [item], active: item), .seekAndPlay(itemID: item.id, time: 5))
        XCTAssertEqual(decide(go(1001, page: 108), [item], active: item), .seekAndPlay(itemID: item.id, time: 6))
    }

    func test_ignoredWhenNothingMatches() {
        let item = song(page: 108, [cue(1, at: 5), cue(nil, at: 7)])
        XCTAssertEqual(decide(.other(command: 0x02), [item], active: item), .ignore(.notGo))
        XCTAssertEqual(decide(.go(cueThousandths: 1000, executor: nil), [item], active: item), .ignore(.noExecutor))
        XCTAssertEqual(decide(go(1000, page: 109), [item], active: item), .ignore(.noSong))
        XCTAssertEqual(decide(go(1000, page: 108), [song(page: nil, [cue(1, at: 5)])], active: nil), .ignore(.noSong))
        XCTAssertEqual(decide(go(3000, page: 108), [item], active: item), .ignore(.noCue))
    }

    /// `MA2CueNumber` renders every number outside its domain as 0, which must
    /// not make cue 0 match them.
    func test_cueZero_neverMatches() {
        let item = song(page: 108, [cue(nil, at: 7), cue(0, at: 8), cue(10_000, at: 9)])
        XCTAssertEqual(decide(go(0, page: 108), [item], active: item), .ignore(.noCue))
    }

    func test_sharedExecutor_usesOnlyTheActiveSong() {
        let first = song(page: 1, [cue(1, at: 10)])
        let second = song(page: 1, [cue(1, at: 20)])
        let other = song(page: 2, [cue(1, at: 30)])
        XCTAssertEqual(decide(go(1000, page: 1), [first, second, other], active: second),
                       .seekAndPlay(itemID: second.id, time: 20))
        XCTAssertEqual(decide(go(1000, page: 1), [first, second, other], active: other), .ignore(.ambiguousSong))
        XCTAssertEqual(decide(go(1000, page: 1), [first, second], active: nil), .ignore(.ambiguousSong))
    }

    // MARK: - Echo

    func test_playingNearTheCue_isAnEcho() {
        let item = song(page: 108, [cue(1, at: 10)])
        for position in [9.5, 10, 10.07, 10.5] {
            XCTAssertEqual(decide(go(1000, page: 108), [item], active: item, playingAt: position), .ignore(.echo), "\(position)")
        }
        for position in [9.49, 10.51, 60] {
            let decision = decide(go(1000, page: 108), [item], active: item, playingAt: position)
            XCTAssertEqual(decision, .seekAndPlay(itemID: item.id, time: 10), "\(position)")
        }
    }

    func test_pausedOnTheCue_plays() {
        let item = song(page: 108, [cue(1, at: 10)])
        XCTAssertEqual(decide(go(1000, page: 108), [item], active: item, pausedAt: 10),
                       .seekAndPlay(itemID: item.id, time: 10))
    }

    /// Both songs start at timecode 0, so the console fires both sequences.
    func test_anotherSongsCueAtTheSameTimecode_isAnEcho() {
        let playing = song(page: 101, [cue(1, at: 10)])
        let other = song(page: 102, [cue(1, at: 10)])
        XCTAssertEqual(decide(go(1000, page: 102), [playing, other], active: playing, playingAt: 10.07), .ignore(.echo))
    }

    /// Same position, but an hour apart in timecode: a deliberate Go.
    func test_anotherSongsCueAtADifferentTimecode_switchesSong() {
        let playing = song(page: 101, [cue(1, at: 10)])
        let other = song(page: 102, startFrames: 30 * 3600, [cue(1, at: 10)])
        XCTAssertEqual(decide(go(1000, page: 102), [playing, other], active: playing, playingAt: 10.07),
                       .seekAndPlay(itemID: other.id, time: 10))
    }

    /// The playing song's own start timecode counts too.
    func test_playingSongsStartTimecode_isPartOfTheComparison() {
        let playing = song(page: 101, startFrames: 30 * 3600, [cue(1, at: 10)])
        let sameHour = song(page: 102, startFrames: 30 * 3600, [cue(1, at: 10)])
        let zero = song(page: 103, [cue(1, at: 10)])
        let items = [playing, sameHour, zero]
        XCTAssertEqual(decide(go(1000, page: 102), items, active: playing, playingAt: 10.07), .ignore(.echo))
        XCTAssertEqual(decide(go(1000, page: 103), items, active: playing, playingAt: 10.07),
                       .seekAndPlay(itemID: zero.id, time: 10))
    }

    /// A start timecode of one hour, reached by a song that starts at zero.
    /// `30df` counts 30 nominal frames per second, not 29.97.
    func test_startTimecode_usesTheNominalFramerate() {
        for framerate in SMPTEFramerate.allCases {
            let playing = song(page: 101, [cue(1, at: 10)])
            let other = song(page: 102, startFrames: framerate.framesPerSecond * 3600, [cue(1, at: 10)])
            XCTAssertEqual(
                decide(go(1000, page: 102), [playing, other], active: playing, playingAt: 3610, framerate: framerate),
                .ignore(.echo),
                framerate.rawValue
            )
        }
    }
}
