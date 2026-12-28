import XCTest
@testable import OnlyCue

/// #907 — replacing an exported folder must never cost the user their media.
/// The folder being replaced often holds the only copy of the files being
/// exported: a bundle opened on another Mac plays from its own `media/`.
final class ExportFolderTests: XCTestCase {

    var tempRoot: URL!
    let fileManager = FileManager.default

    override func setUpWithError() throws {
        tempRoot = fileManager.temporaryDirectory
            .appendingPathComponent("exportfolder-\(UUID().uuidString)", isDirectory: true)
        try fileManager.createDirectory(at: tempRoot, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws {
        try? fileManager.removeItem(at: tempRoot)
    }

    // MARK: - Fixtures

    var show: URL { tempRoot.appendingPathComponent("Show", isDirectory: true) }

    /// A bundle at `Show/` whose `media/` holds the only copy of each file.
    func makeBundle(files: [String]) throws -> ProjectModel {
        let media = show.appendingPathComponent("media", isDirectory: true)
        try fileManager.createDirectory(at: media, withIntermediateDirectories: true)
        for name in files {
            try Data(name.utf8).write(to: media.appendingPathComponent(name))
        }
        try Data("old".utf8).write(to: show.appendingPathComponent("Show.cuelist"))
        let items = files.map { name in
            MediaItem(
                id: UUID(),
                media: MediaReference(displayName: name, kind: .video, duration: 1, bookmarkData: Data([9])),
                cues: []
            )
        }
        return ProjectModel(
            schemaVersion: ProjectModel.currentSchemaVersion,
            id: UUID(),
            name: "Show",
            cuePointTypes: [],
            items: items,
            activeItemID: items.first?.id
        )
    }

    /// Plans an export that reads from the bundle's own `media/`, with the files
    /// in `missing` not located.
    func plan(_ model: ProjectModel, missing: Set<String> = []) -> BundleLayout {
        BundleLayout.plan(model.items.map { item in
            let name = item.media.displayName
            let url = show.appendingPathComponent("media").appendingPathComponent(name)
            return .init(id: item.id, name: name, url: missing.contains(name) ? nil : url)
        })
    }

    func export(
        _ layout: BundleLayout,
        _ model: ProjectModel,
        to folder: URL,
        documentDirectory: URL? = nil,
        openDocuments: [URL] = [],
        fileManager: FileManager = .default
    ) throws {
        try ExportFolder.write(
            layout: layout,
            to: folder,
            documentDirectory: documentDirectory,
            openDocuments: openDocuments,
            fileManager: fileManager
        ) { try BundleWriter.write(layout: layout, model: model, to: $0) }
    }

    func contents(of folder: URL) throws -> [String: Data] {
        var result: [String: Data] = [:]
        for path in try fileManager.subpathsOfDirectory(atPath: folder.path) {
            var isDirectory: ObjCBool = false
            let url = folder.appendingPathComponent(path)
            guard fileManager.fileExists(atPath: url.path, isDirectory: &isDirectory), !isDirectory.boolValue else { continue }
            result[path] = try Data(contentsOf: url)
        }
        return result
    }

    func assertRefuses(
        layout: BundleLayout,
        model: ProjectModel,
        documentDirectory: URL? = nil,
        openDocuments: [URL] = [],
        line: UInt = #line
    ) throws {
        let before = try contents(of: show)
        XCTAssertThrowsError(try export(
            layout, model, to: show, documentDirectory: documentDirectory, openDocuments: openDocuments
        ), line: line) {
            XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError, line: line)
        }
        XCTAssertEqual(try contents(of: show), before, line: line)
    }

    // MARK: - Replacing

    func test_write_replacingTheBundleThatHoldsTheMedia_keepsEveryFile() throws {
        let model = try makeBundle(files: ["1.mp4", "2.mp4"])
        let layout = plan(model)

        try export(layout, model, to: show)

        let files = try contents(of: show)
        XCTAssertEqual(files["media/1.mp4"], Data("1.mp4".utf8))
        XCTAssertEqual(files["media/2.mp4"], Data("2.mp4".utf8))
        let cuelist = try XCTUnwrap(files["Show.cuelist"])
        XCTAssertEqual(
            try CueListDocument.decodeModel(from: cuelist).items.map(\.media.bundlePath),
            ["media/1.mp4", "media/2.mp4"]
        )
        XCTAssertEqual(try fileManager.contentsOfDirectory(atPath: tempRoot.path), ["Show"])
    }

    func test_write_replacingAPotPlayerFolderThatHoldsTheVideos_keepsEveryFile() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let video = show.appendingPathComponent("1.mp4")
        try fileManager.moveItem(at: show.appendingPathComponent("media/1.mp4"), to: video)
        try fileManager.removeItem(at: show.appendingPathComponent("Show.cuelist"))
        let layout = PotPlayerBundleWriter.layout(
            for: [.init(id: model.items[0].id, name: "1.mp4", url: video)],
            in: show
        )

        try ExportFolder.write(layout: layout, to: show, documentDirectory: nil, openDocuments: []) {
            try PotPlayerBundleWriter.write(layout: layout, model: model, to: $0)
        }

        XCTAssertEqual(try contents(of: show)["1.mp4"], Data("1.mp4".utf8))
    }

    func test_write_replacingWhenTheProjectPlaysFromElsewhere_dropsWhatTheOldFolderHeld() throws {
        let model = try makeBundle(files: ["1.mp4"])
        try Data("stale".utf8).write(to: show.appendingPathComponent("media/removed.mp4"))
        let original = tempRoot.appendingPathComponent("1.mp4")
        try Data("1.mp4".utf8).write(to: original)
        defer { try? fileManager.removeItem(at: original) }
        let layout = BundleWriter.layout(for: [.init(id: model.items[0].id, name: "1.mp4", url: original)], in: show)

        try export(layout, model, to: show)

        XCTAssertEqual(try contents(of: show).keys.sorted(), ["Show.cuelist", "media/1.mp4"])
    }

    // MARK: - Failing

    func test_write_whenACopyFails_leavesTheOldFolderUnchanged() throws {
        let model = try makeBundle(files: ["1.mp4", "2.mp4"])
        let layout = plan(model)
        try fileManager.removeItem(at: show.appendingPathComponent("media/2.mp4"))
        let before = try contents(of: show)

        XCTAssertThrowsError(try export(layout, model, to: show))

        XCTAssertEqual(try contents(of: show), before)
        XCTAssertEqual(try fileManager.contentsOfDirectory(atPath: tempRoot.path), ["Show"])
    }

    func test_write_toANewName_whenACopyFails_leavesNothingBehind() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let layout = plan(model)
        try fileManager.removeItem(at: show.appendingPathComponent("media/1.mp4"))
        let new = tempRoot.appendingPathComponent("New", isDirectory: true)
        var staging: URL?

        XCTAssertThrowsError(try ExportFolder.write(layout: layout, to: new, documentDirectory: nil, openDocuments: []) {
            staging = $0.deletingLastPathComponent()
            try BundleWriter.write(layout: layout, model: model, to: $0)
        })

        XCTAssertFalse(fileManager.fileExists(atPath: new.path))
        XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(staging).path))
    }

    func test_write_whenTheSwapFails_leavesTheOldFolderUnchanged() throws {
        final class FailingSwap: FileManager {
            override func replaceItem(
                at originalItemURL: URL,
                withItemAt newItemURL: URL,
                backupItemName: String?,
                options: FileManager.ItemReplacementOptions = [],
                resultingItemURL: AutoreleasingUnsafeMutablePointer<NSURL?>?
            ) throws {
                throw CocoaError(.fileWriteUnknown)
            }
        }
        let model = try makeBundle(files: ["1.mp4"])
        let layout = plan(model)
        let before = try contents(of: show)

        XCTAssertThrowsError(try export(layout, model, to: show, fileManager: FailingSwap()))

        XCTAssertEqual(try contents(of: show), before)
    }

    // MARK: - Missing media

    /// The files an export could not locate may be the ones in the folder it is
    /// about to replace, so a "successful" export would delete them.
    func test_write_withMissingMedia_refusesToReplace() throws {
        let model = try makeBundle(files: ["1.mp4", "2.mp4"])
        for missing: Set<String> in [["1.mp4", "2.mp4"], ["2.mp4"]] {
            try assertRefuses(layout: plan(model, missing: missing), model: model)
        }
    }

    func test_write_withMissingMedia_toANewName_exportsTheRest() throws {
        let model = try makeBundle(files: ["1.mp4", "2.mp4"])
        let layout = plan(model, missing: ["2.mp4"])
        let new = tempRoot.appendingPathComponent("New", isDirectory: true)

        try export(layout, model, to: new)

        XCTAssertEqual(try contents(of: new).keys.sorted(), ["New.cuelist", "media/1.mp4"])
    }

    // MARK: - Files still in use

    /// The open project finds its media by path once the folder is replaced, so a
    /// clip must not end up under a name another clip had.
    func test_write_replacingAReorderedBundle_keepsEachFileUnderItsName() throws {
        var model = try makeBundle(files: ["Song.mp4", "Song-2.mp4", "Song-3.mp4"])
        let media = show.appendingPathComponent("media", isDirectory: true)
        model.items.reverse()
        let layout = BundleWriter.layout(
            for: model.items.map { item in
                .init(id: item.id, name: "Song.mp4", url: media.appendingPathComponent(item.media.displayName))
            },
            in: show
        )

        try export(layout, model, to: show)

        let files = try contents(of: show)
        XCTAssertEqual(files["media/Song-3.mp4"], Data("Song-3.mp4".utf8))
        XCTAssertEqual(files["media/Song-2.mp4"], Data("Song-2.mp4".utf8))
        XCTAssertEqual(files["media/Song.mp4"], Data("Song.mp4".utf8))
    }

    func test_write_whenAFileWouldChangeItsName_refusesToReplace() throws {
        let model = try makeBundle(files: ["Song-2.mp4"])
        let url = show.appendingPathComponent("media/Song-2.mp4")
        let layout = BundleLayout.plan([.init(id: model.items[0].id, name: "Song.mp4", url: url)])

        try assertRefuses(layout: layout, model: model)
    }

    func test_write_whenMediaWouldMoveWithinTheFolder_refusesToReplace() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let layout = plan(model)
        let before = try contents(of: show)

        XCTAssertThrowsError(try ExportFolder.write(layout: layout, to: show, documentDirectory: nil, openDocuments: []) {
            try PotPlayerBundleWriter.write(layout: layout, model: model, to: $0)
        }) { XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError) }
        XCTAssertEqual(try contents(of: show), before)
    }

    func test_write_replacingTheOpenProjectsOwnBundle_succeeds() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let layout = plan(model)

        let open = [show.appendingPathComponent("Show.cuelist")]
        try export(layout, model, to: show, documentDirectory: show, openDocuments: open)

        XCTAssertNotEqual(try contents(of: show)["Show.cuelist"], Data("old".utf8))
    }

    func test_write_whenTheOpenProjectsFileWouldBeDeleted_refusesToReplace() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let edit = show.appendingPathComponent("My Edit.cuelist")
        try Data("edit".utf8).write(to: edit)

        try assertRefuses(layout: plan(model), model: model, documentDirectory: show, openDocuments: [edit])
    }

    /// Every open project answers the menu command (#889), so one project can be
    /// about to replace the bundle another one is saved in.
    func test_write_whenAnotherOpenProjectIsSavedThere_refusesToReplace() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let open = [show.appendingPathComponent("Show.cuelist")]

        for directory in [nil, tempRoot] as [URL?] {
            try assertRefuses(layout: plan(model), model: model, documentDirectory: directory, openDocuments: open)
        }
    }

    func test_write_anEmptyProject_refusesToReplace() throws {
        var model = try makeBundle(files: ["1.mp4"])
        model.items = []

        try assertRefuses(layout: plan(model), model: model)
    }

    func test_write_whenAFileIsLocked_refusesToReplace_andCopiesAreUnlocked() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let locked = show.appendingPathComponent("media/1.mp4")
        try fileManager.setAttributes([.immutable: true], ofItemAtPath: locked.path)
        defer { try? fileManager.setAttributes([.immutable: false], ofItemAtPath: locked.path) }
        let layout = plan(model)

        try assertRefuses(layout: layout, model: model)

        let new = tempRoot.appendingPathComponent("New", isDirectory: true)
        try export(layout, model, to: new)
        XCTAssertNoThrow(try fileManager.removeItem(at: new))
    }
}

// MARK: - Symbolic links

extension ExportFolderTests {

    /// Copying the link instead of the file would leave a link to itself once the
    /// folder holding the only real file is replaced.
    func test_write_whenMediaIsALinkIntoTheFolder_keepsTheFile() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let link = tempRoot.appendingPathComponent("1.mp4")
        try fileManager.createSymbolicLink(at: link, withDestinationURL: show.appendingPathComponent("media/1.mp4"))
        let sources = [BundleLayout.Source(id: model.items[0].id, name: "1.mp4", url: link)]

        try export(BundleWriter.layout(for: sources, in: show), model, to: show)

        XCTAssertEqual(try contents(of: show)["media/1.mp4"], Data("1.mp4".utf8))
    }

    func test_write_whenTwoClipsReachOneFileByDifferentPaths_copiesItOnce() throws {
        var model = try makeBundle(files: ["1.mp4"])
        model.items.append(MediaItem(id: UUID(), media: model.items[0].media, cues: []))
        let file = show.appendingPathComponent("media/1.mp4")
        let link = tempRoot.appendingPathComponent("1.mp4")
        try fileManager.createSymbolicLink(at: link, withDestinationURL: file)
        let sources = zip(model.items, [file, link]).map { item, url in
            BundleLayout.Source(id: item.id, name: "1.mp4", url: url)
        }

        try export(BundleWriter.layout(for: sources, in: show), model, to: show)

        XCTAssertEqual(try contents(of: show).keys.sorted(), ["Show.cuelist", "media/1.mp4"])
    }

    func test_write_whenMediaIsALinkToALockedFile_copiesItAndLeavesTheOriginalLocked() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let original = tempRoot.appendingPathComponent("original.mp4")
        try Data("original".utf8).write(to: original)
        try fileManager.setAttributes([.immutable: true], ofItemAtPath: original.path)
        defer { try? fileManager.setAttributes([.immutable: false], ofItemAtPath: original.path) }
        let link = tempRoot.appendingPathComponent("1.mp4")
        try fileManager.createSymbolicLink(at: link, withDestinationURL: original)
        let sources = [BundleLayout.Source(id: model.items[0].id, name: "1.mp4", url: link)]

        let bundle = tempRoot.appendingPathComponent("Bundle", isDirectory: true)
        try export(BundleWriter.layout(for: sources, in: bundle), model, to: bundle)
        let potPlayer = tempRoot.appendingPathComponent("PotPlayer", isDirectory: true)
        let layout = PotPlayerBundleWriter.layout(for: sources, in: potPlayer)
        try ExportFolder.write(layout: layout, to: potPlayer, documentDirectory: nil, openDocuments: []) {
            try PotPlayerBundleWriter.write(layout: layout, model: model, to: $0)
        }

        XCTAssertEqual(try fileManager.attributesOfItem(atPath: original.path)[.immutable] as? Bool, true)
        for copy in [bundle.appendingPathComponent("media/1.mp4"), potPlayer.appendingPathComponent("1.mp4")] {
            let type = try fileManager.attributesOfItem(atPath: copy.path)[.type] as? FileAttributeType
            XCTAssertEqual(type, .typeRegular)
        }
    }

    func test_write_replacingALinkToAFolder_replacesTheFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let real = tempRoot.appendingPathComponent("Real", isDirectory: true)
        try fileManager.moveItem(at: show, to: real)
        try fileManager.createSymbolicLink(at: show, withDestinationURL: real)
        let layout = plan(model)

        try export(layout, model, to: show)

        XCTAssertEqual(try contents(of: real)["media/1.mp4"], Data("1.mp4".utf8))
        XCTAssertNotEqual(try contents(of: real)["Show.cuelist"], Data("old".utf8))
        XCTAssertNoThrow(try fileManager.destinationOfSymbolicLink(atPath: show.path))
    }
}
