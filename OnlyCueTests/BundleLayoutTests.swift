import XCTest
@testable import OnlyCue

/// #640 — `BundleLayout` is the pure core of Export Bundle: given each media
/// item's resolved source URL (nil = couldn't locate), it plans the `media/`
/// folder — deduping shared files, renaming name collisions deterministically,
/// assigning each item its `bundlePath`, and listing the unresolved items for
/// the option-C warning.
final class BundleLayoutTests: XCTestCase {

    private func src(_ name: String, _ url: URL?, id: UUID = UUID()) -> BundleLayout.Source {
        BundleLayout.Source(id: id, name: name, url: url)
    }

    func test_dedupe_sameSourceCopiedOnce() {
        let shared = URL(fileURLWithPath: "/a/song.wav")
        let itemA = src("song.wav", shared)
        let itemB = src("song.wav", shared)

        let layout = BundleLayout.plan([itemA, itemB])

        XCTAssertEqual(layout.entries.count, 1)
        XCTAssertEqual(layout.entries[0].itemIDs.count, 2)
        XCTAssertEqual(layout.bundlePathByItem[itemA.id], "media/song.wav")
        XCTAssertEqual(layout.bundlePathByItem[itemB.id], "media/song.wav")
    }

    func test_collision_differentSourcesSameNameRenamed() {
        let itemA = src("track.wav", URL(fileURLWithPath: "/a/track.wav"))
        let itemB = src("track.wav", URL(fileURLWithPath: "/b/track.wav"))

        let layout = BundleLayout.plan([itemA, itemB])

        XCTAssertEqual(layout.entries.count, 2)
        XCTAssertEqual(layout.bundlePathByItem[itemA.id], "media/track.wav")
        XCTAssertEqual(layout.bundlePathByItem[itemB.id], "media/track-2.wav")
    }

    /// #916 — a `.pbf` drops the extension, so two files that differ only there
    /// (or only in case, on a case-insensitive disk) would share one.
    func test_uniqueStems_namesDifferWithoutTheirExtension() {
        let names = ["Song.wav", "Song.mp4", "song.mov", "Song-2.mp3", "Other.wav"]
        let sources = names.enumerated().map { src($1, URL(fileURLWithPath: "/\($0)/\($1)")) }

        let unique = BundleLayout.plan(sources, uniqueStems: true)
        XCTAssertEqual(unique.entries.map(\.destName), ["Song.wav", "Song-2.mp4", "song-3.mov", "Song-2-2.mp3", "Other.wav"])

        // Export Bundle keeps its names.
        XCTAssertEqual(BundleLayout.plan(sources).entries.map(\.destName), names)
    }

    func test_missing_unresolvedItemsListedNotCopied() {
        let ok = src("ok.wav", URL(fileURLWithPath: "/a/ok.wav"))
        let gone = src("gone.wav", nil)

        let layout = BundleLayout.plan([ok, gone])

        XCTAssertEqual(layout.missing, [gone.id])
        XCTAssertEqual(layout.entries.count, 1)
        XCTAssertNil(layout.bundlePathByItem[gone.id])
    }
}
