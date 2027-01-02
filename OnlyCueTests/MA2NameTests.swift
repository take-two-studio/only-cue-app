import XCTest
@testable import OnlyCue

/// What grandMA2 accepts and shows, as tested on onPC 3.9.63 (#908, #954). The C# twin
/// is `windows/OnlyCue.Core.Tests/ShowControl/Ma2/Ma2NameTests.cs`.
final class MA2NameTests: XCTestCase {

    func test_sanitize_keepsWhatALabelAccepts() {
        let cases: [(raw: String, expected: String)] = [
            ("Opening", "Opening"),
            ("開場  Intro", "Intro"),
            ("Café  Set", "Caf Set"),
            ("a\"b\"c", "abc"),
            ("純中文", "OnlyCue 12"),
            ("   ", "OnlyCue 12"),
            ("Rock & Roll", "Rock Roll"), // Error #13 in a label
            ("A,B;C?", "A B C"),
            ("Go! [Remix] {x} ~$5", "Go Remix x 5"),
            ("a\\b^c|d", "a b c d"), // Error #3 in any command
            ("Don't Stop (Live) #1 - 50% * a/b.c:d <e>=@_`+", "Don't Stop (Live) #1 - 50% * a/b.c:d <e>=@_`+"),
            ("夜曲\u{3000}Live", "Live"),
            ("---", "---"),
            ("Катюша", "Катюша"), // no ASCII at all, but shown
            ("Cafe\u{301} Set", "Cafe Set"), // a file name from a Mac
            ("周杰倫 × 五月天", "OnlyCue 12"),
            ("周杰倫 × Mayday", "x Mayday"),
            ("Jay (Live) × Mayday", "Jay (Live) x Mayday"),
            ("\u{FFFD}\u{FFFD} - \u{FFFD}", "OnlyCue 12"),
            ("Don’t Stop – Live", "Don't Stop - Live"),
            ("!?", "OnlyCue 12"),
            ("告白氣球 ()", "OnlyCue 12"),
            ("a\u{7F}b", "ab")
        ]
        for (raw, expected) in cases {
            XCTAssertEqual(MA2Name.sanitize(raw, fallbackSlot: 12), expected, raw)
        }
    }

    func test_sequenceName_prefersAUsableTypedName() {
        let cases: [(names: (typed: String?, song: String), expected: String)] = [
            (("Intro & Verse", "Song"), "Intro Verse"),
            (("Café Über", "Song"), "Café Über"), // onPC shows accents
            (("晴天", "Sunny Day"), "Sunny Day"),
            (("晴天", "晴天"), "OnlyCue 12"),
            (("  ", "Song"), "Song"),
            ((nil, "Song"), "Song"),
            (("OnlyCue 12", "Song"), "OnlyCue 12")
        ]
        for ((typed, song), expected) in cases {
            XCTAssertEqual(MA2Name.sequenceName(typed: typed, songName: song, slot: 12), expected, "\(typed ?? "nil") / \(song)")
        }
    }

    func test_cueText_keepsWhatACueNameAccepts() {
        let cases: [(raw: String, expected: String)] = [
            ("Verse 1, go! [A] & $5; ok? ~{}", "Verse 1, go! [A] & $5; ok? ~{}"),
            ("say \"hi\" a|b^c\\d", "say hi a b c d"),
            ("副歌", ""), // shown blank; empty shows "Cue <n>"
            ("副歌！", ""),
            ("副歌 2", "2"),
            ("Refrão", "Refrão"),
            ("Куплет Ґ, Άλφα Ω, Łódź Œ", "Куплет Ґ, Άλφα Ω, Łódź Œ"), // onPC shows these letters
            ("Šárka Ò Ý Сѐ ἀρχή", "Sárka O Y Се αρχή"), // and these as blank
            ("Cafe\u{301}", "Café"),
            ("8×2 bars, 45° ±3", "8x2 bars, 45° ±3"),
            ("Verse→Chorus～Out −3", "Verse Chorus-Out -3"),
            ("Chorus〜Out, don´t", "Chorus-Out, don't"),
            ("副歌 × 主歌", ""),
            ("副歌 (×2)", "(x2)"),
            ("Beyoncé × Катя", "Beyoncé x Катя"),
            ("Don’t “stop” – go", "Don't stop - go"),
            ("Intro，Verse…Chorus（x2）", "Intro Verse Chorus x2"),
            ("???", "???"),
            ("", "")
        ]
        for (raw, expected) in cases {
            XCTAssertEqual(MA2Name.cueText(raw), expected, raw)
        }
    }

    func test_note_isCleanedLineByLine() {
        XCTAssertEqual(MA2Name.note("wait for band\r\n等鼓手\n2 beats 後"), "wait for band\n2 beats")
    }

    func test_pluginName_canBeAFileNameThatTheConsoleImports() {
        let cases: [(sequence: String, expected: String)] = [
            ("Set * <One>", "Set One 18"),
            ("***", "OnlyCue 18"),
            ("It`s Café", "It s Caf 18"), // Error #42 on import
            ("Night Live", "Night Live 18"),
            ("OnlyCue 18", "OnlyCue 18"),
            ("OnlyCue 6", "OnlyCue 6 18")
        ]
        for (sequence, expected) in cases {
            XCTAssertEqual(MA2Name.pluginName(sequenceName: sequence, slot: 18), expected, sequence)
        }
    }

    func test_savedDefaultName_countsAsNotTyped() {
        // The single-song sheet saved the default as if it had been typed.
        XCTAssertNil(MA2Name.typed("OnlyCue 5", songName: "告白氣球", slot: 5))
        XCTAssertNil(MA2Name.typed("OnlyCue 5", songName: "Катюша", slot: 5))
        // It kept the name when the slot was changed afterwards.
        XCTAssertNil(MA2Name.typed("OnlyCue 1", songName: "告白氣球", slot: 18))
        XCTAssertEqual(MA2Name.typed("OnlyCue 1", songName: "Live", slot: 18), "OnlyCue 1")
        XCTAssertEqual(MA2Name.typed("OnlyCue Live", songName: "告白氣球", slot: 18), "OnlyCue Live")
        XCTAssertNil(MA2Name.typed("Live", songName: "晴天 Live", slot: 5))
        XCTAssertNil(MA2Name.typed("晴天", songName: "Sunny", slot: 5))
        XCTAssertEqual(MA2Name.typed("OnlyCue 5", songName: "Live", slot: 5), "OnlyCue 5")
        XCTAssertEqual(MA2Name.typed("Sunny", songName: "晴天 Live", slot: 5), "Sunny")
    }
}
