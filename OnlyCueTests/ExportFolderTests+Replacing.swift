import XCTest
@testable import OnlyCue

// MARK: - Removed clips

extension ExportFolderTests {

    /// Undo can bring back a removed clip, but not its only file.
    func test_write_whenARemovedClipsFileIsOnlyInTheFolder_refusesToReplace() throws {
        var model = try makeBundle(files: ["1.mp4", "2.mp4"])
        model.items.removeLast()

        try assertRefuses(layout: plan(model), model: model)
    }

    /// The project is saved in the folder, but its remaining clip plays from elsewhere.
    func test_write_whenARemovedClipsFileIsInTheProjectsOwnBundle_refusesToReplace() throws {
        let model = try makeBundle(files: ["2.mp4"])
        let original = tempRoot.appendingPathComponent("1.mp4")
        try Data("1.mp4".utf8).write(to: original)
        let layout = BundleWriter.layout(for: [.init(id: model.items[0].id, name: "1.mp4", url: original)], in: show)

        try assertRefuses(
            layout: layout,
            model: model,
            documentURL: show.appendingPathComponent("Show.cuelist"),
            openDocuments: [show.appendingPathComponent("Show.cuelist")]
        )
    }

    /// The new clip takes the removed one's name, so the path alone looks kept.
    func test_write_whenANewClipTakesARemovedClipsName_refusesToReplace() throws {
        let model = try makeBundle(files: ["1.mp4", "2.mp4"])
        let other = tempRoot.appendingPathComponent("2.mp4")
        try Data("other".utf8).write(to: other)
        let layout = BundleWriter.layout(
            for: [
                .init(id: model.items[0].id, name: "1.mp4", url: show.appendingPathComponent("media/1.mp4")),
                .init(id: model.items[1].id, name: "2.mp4", url: other)
            ],
            in: show
        )

        try assertRefuses(layout: layout, model: model)
    }

    /// The remaining clip's file has the same content, but undo looks for the removed
    /// clip's own file.
    func test_write_whenARemovedClipsFileHasATwin_refusesToReplace() throws {
        var model = try makeBundle(files: ["1.mp4", "2.mp4"])
        try Data("1.mp4".utf8).write(to: show.appendingPathComponent("media/2.mp4"))
        model.items.removeLast()

        try assertRefuses(layout: plan(model), model: model)
    }

    /// The usual case on the Mac that made the bundle: the clip still plays from
    /// its original, and the folder holds a copy of it.
    func test_write_whenTheFolderHoldsACopyOfTheClip_replacesTheProjectsOwnBundle() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let original = tempRoot.appendingPathComponent("1.mp4")
        try fileManager.copyItem(at: show.appendingPathComponent("media/1.mp4"), to: original)
        let layout = BundleWriter.layout(for: [.init(id: model.items[0].id, name: "1.mp4", url: original)], in: show)
        let open = [show.appendingPathComponent("Show.cuelist")]

        XCTAssertNoThrow(try export(layout, model, to: show, documentURL: show.appendingPathComponent("Show.cuelist"), openDocuments: open))
    }

    /// Mac volumes normally treat these as one name, so the new file would take the
    /// place of the old one.
    func test_write_whenANewClipsNameDiffersOnlyInCase_refusesToReplace() throws {
        let model = try makeBundle(files: ["Song.mp4"])
        let other = tempRoot.appendingPathComponent("song.mp4")
        try Data("other".utf8).write(to: other)
        let layout = BundleWriter.layout(for: [.init(id: model.items[0].id, name: "song.mp4", url: other)], in: show)

        try assertRefuses(
            layout: layout,
            model: model,
            documentURL: show.appendingPathComponent("Show.cuelist"),
            openDocuments: [show.appendingPathComponent("Show.cuelist")]
        )
    }

    /// Clips that play from outside the folder are named after the project, so their
    /// copies can trade names or get new ones. No file is lost.
    func test_write_whenCopiesInTheFolderChangeNames_replacesTheProjectsOwnBundle() throws {
        let model = try makeBundle(files: ["Song.mp4", "Song-2.mp4", "3.mp4"])
        let sources = try zip(model.items, ["Song-2.mp4", "Song.mp4", "3.mp4"]).map { item, file in
            let original = tempRoot.appendingPathComponent(file)
            try fileManager.copyItem(at: show.appendingPathComponent("media").appendingPathComponent(file), to: original)
            return BundleLayout.Source(id: item.id, name: file == "3.mp4" ? "Intro.mp4" : "Song.mp4", url: original)
        }
        let open = [show.appendingPathComponent("Show.cuelist")]

        try export(
            BundleWriter.layout(for: sources, in: show),
            model,
            to: show,
            documentURL: show.appendingPathComponent("Show.cuelist"),
            openDocuments: open
        )

        let files = try contents(of: show)
        XCTAssertEqual(files["media/Song.mp4"], Data("Song-2.mp4".utf8))
        XCTAssertEqual(files["media/Song-2.mp4"], Data("Song.mp4".utf8))
        XCTAssertEqual(files["media/Intro.mp4"], Data("3.mp4".utf8))
    }

    func test_write_ignoresHiddenFilesInTheFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])
        try Data().write(to: show.appendingPathComponent("media/.DS_Store"))

        XCTAssertNoThrow(try export(plan(model), model, to: show))
    }
}

// MARK: - Access rules

extension ExportFolderTests {

    private func denyDelete(_ url: URL) throws {
        let chmod = try Process.run(
            URL(fileURLWithPath: "/bin/chmod"),
            arguments: ["+a", "everyone deny delete", url.path]
        )
        chmod.waitUntilExit()
        XCTAssertEqual(chmod.terminationStatus, 0)
    }

    /// The access rule would stop the old folder from being cleaned up.
    func test_write_whenAFileInTheOldFolderMustNotBeDeleted_replacesIt() throws {
        let model = try makeBundle(files: ["1.mp4"])
        try denyDelete(show.appendingPathComponent("media/1.mp4"))
        let layout = plan(model)
        var staging: URL?

        try ExportFolder.write(layout: layout, to: show, documentURL: nil, openDocuments: []) {
            staging = $0.deletingLastPathComponent()
            try BundleWriter.write(layout: layout, model: model, to: $0)
        }

        XCTAssertEqual(try contents(of: show)["media/1.mp4"], Data("1.mp4".utf8))
        XCTAssertNotEqual(try contents(of: show)["Show.cuelist"], Data("old".utf8))
        XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(staging).path))
    }

    func test_write_doesNotCopyARuleAgainstDeleting() throws {
        let model = try makeBundle(files: ["1.mp4"])
        try denyDelete(show.appendingPathComponent("media/1.mp4"))
        let new = tempRoot.appendingPathComponent("New", isDirectory: true)

        try export(plan(model), model, to: new)

        XCTAssertNoThrow(try fileManager.removeItem(at: new))
        // Lets tearDown delete the fixture.
        try Process.run(URL(fileURLWithPath: "/bin/chmod"), arguments: ["-RN", show.path]).waitUntilExit()
    }
}

// MARK: - Shared folders

extension ExportFolderTests {

    private func accessRules(of url: URL) throws -> String {
        let pipe = Pipe()
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/ls")
        process.arguments = ["-lde", url.path]
        process.standardOutput = pipe
        try process.run()
        let output = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return String(bytes: output, encoding: .utf8)?
            .split(separator: "\n").dropFirst().joined(separator: "\n") ?? ""
    }

    /// A team folder can let everyone edit what is put in it. The export is built
    /// elsewhere, so it has to be given those rules.
    func test_write_inASharedFolder_getsTheAccessRulesOfThatFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let shared = tempRoot.appendingPathComponent("Shared", isDirectory: true)
        try fileManager.createDirectory(at: shared, withIntermediateDirectories: true)
        let rule = "everyone allow read,write,append,delete,add_file,add_subdirectory,delete_child,file_inherit,directory_inherit"
        let chmod = try Process.run(URL(fileURLWithPath: "/bin/chmod"), arguments: ["+a", rule, shared.path])
        chmod.waitUntilExit()
        // What the system gives a folder and a file created there directly.
        let direct = shared.appendingPathComponent("Direct/media", isDirectory: true)
        try fileManager.createDirectory(at: direct, withIntermediateDirectories: true)
        try Data().write(to: direct.appendingPathComponent("1.mp4"))
        let expected = try ["Direct", "Direct/media", "Direct/media/1.mp4"].map {
            try accessRules(of: shared.appendingPathComponent($0))
        }
        XCTAssertTrue(expected.allSatisfy { $0.contains("inherited allow") })

        let bundle = shared.appendingPathComponent("Show", isDirectory: true)
        // The second export replaces the first.
        for _ in 1...2 {
            try export(plan(model), model, to: bundle)

            let actual = try ["Show", "Show/media", "Show/media/1.mp4"].map {
                try accessRules(of: shared.appendingPathComponent($0))
            }
            XCTAssertEqual(actual, expected)
        }
    }

    /// A team folder can also be shared through its group, without access rules.
    func test_write_inAFolderSharedThroughItsGroup_getsThatGroup() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let shared = tempRoot.appendingPathComponent("Shared", isDirectory: true)
        try fileManager.createDirectory(at: shared, withIntermediateDirectories: true)
        func group(_ url: URL) throws -> Int? {
            try fileManager.attributesOfItem(atPath: url.path)[.groupOwnerAccountID] as? Int
        }
        // Every user is in it, and it is not the group of the temporary folder.
        let everyone = 12
        XCTAssertNotEqual(try group(shared), everyone)
        try fileManager.setAttributes([.groupOwnerAccountID: everyone], ofItemAtPath: shared.path)

        // The second export replaces the first.
        for _ in 1...2 {
            try export(plan(model), model, to: shared.appendingPathComponent("Show"))

            for path in ["Show", "Show/Show.cuelist", "Show/media", "Show/media/1.mp4"] {
                XCTAssertEqual(try group(shared.appendingPathComponent(path)), everyone, path)
            }
        }
    }

    /// A team folder can let everyone edit what is in it, but not delete it.
    func test_write_inASharedFolderThatForbidsDeleting_getsTheAccessRulesOfThatFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let shared = tempRoot.appendingPathComponent("Shared", isDirectory: true)
        try fileManager.createDirectory(at: shared, withIntermediateDirectories: true)
        // Lets tearDown delete the fixture.
        defer { try? Process.run(URL(fileURLWithPath: "/bin/chmod"), arguments: ["-RN", shared.path]).waitUntilExit() }
        for rule in ["everyone allow read,write,append,add_file,add_subdirectory", "everyone deny delete"] {
            let chmod = try Process.run(
                URL(fileURLWithPath: "/bin/chmod"),
                arguments: ["+a", rule + ",file_inherit,directory_inherit", shared.path]
            )
            chmod.waitUntilExit()
            XCTAssertEqual(chmod.terminationStatus, 0)
        }
        let direct = shared.appendingPathComponent("Direct/media", isDirectory: true)
        try fileManager.createDirectory(at: direct, withIntermediateDirectories: true)
        try Data().write(to: direct.appendingPathComponent("1.mp4"))
        let layout = plan(model)
        var staging: URL?

        let bundle = shared.appendingPathComponent("Show", isDirectory: true)
        try ExportFolder.write(layout: layout, to: bundle, documentURL: nil, openDocuments: []) {
            staging = $0.deletingLastPathComponent()
            try BundleWriter.write(layout: layout, model: model, to: $0)
        }

        for path in ["", "/media", "/media/1.mp4"] {
            let expected = try accessRules(of: shared.appendingPathComponent("Direct" + path))
            XCTAssertTrue(expected.contains("inherited allow") && expected.contains("inherited deny"))
            XCTAssertEqual(try accessRules(of: shared.appendingPathComponent("Show" + path)), expected)
        }
        XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(staging).path))

        // The rule also covers the export itself, so the system refuses to replace it.
        let before = try contents(of: bundle)
        XCTAssertThrowsError(try export(layout, model, to: bundle))
        XCTAssertEqual(try contents(of: bundle), before)
    }
}

// MARK: - Interrupted replacements

extension ExportFolderTests {

    /// Renames like the system, except for the calls numbered in `failing` (from 1).
    /// Call 1 swaps the folders in one step. When that fails, 2 moves the old folder
    /// away, 3 moves the new one in, and 4 puts the old one back (or, after a success,
    /// clears it away). Those cannot use flags, which exFAT does not support.
    private func rename(failing: Set<Int>) -> ExportFolder.Rename {
        var call = 0
        return { from, to, flags in
            call += 1
            guard failing.contains(call) || (call > 1 && flags != 0) else { return renamex_np(from, to, flags) }
            errno = EIO
            return -1
        }
    }

    /// Exports over the bundle and returns the temporary folder that was used.
    private func replaceBundle(_ model: ProjectModel, rename: @escaping ExportFolder.Rename) -> (staging: URL?, error: Error?) {
        let layout = plan(model)
        var staging: URL?
        do {
            try ExportFolder.write(layout: layout, to: show, documentURL: nil, openDocuments: [], rename: rename) {
                staging = $0.deletingLastPathComponent()
                try BundleWriter.write(layout: layout, model: model, to: $0)
            }
            return (staging, nil)
        } catch {
            return (staging, error)
        }
    }

    /// exFAT and some network drives.
    func test_write_onAVolumeThatCannotSwap_replacesTheFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let siblings = try fileManager.contentsOfDirectory(atPath: tempRoot.path).sorted()

        let result = replaceBundle(model, rename: rename(failing: [1]))

        XCTAssertNil(result.error)
        XCTAssertEqual(try fileManager.contentsOfDirectory(atPath: tempRoot.path).sorted(), siblings)
        XCTAssertEqual(try contents(of: show)["media/1.mp4"], Data("1.mp4".utf8))
        XCTAssertNotEqual(try contents(of: show)["Show.cuelist"], Data("old".utf8))
        XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(result.staging).path))
    }

    func test_write_whenTheReplacementFails_leavesTheOldFolderUnchanged() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let before = try contents(of: show)

        for failing: Set<Int> in [[1, 2], [1, 3]] {
            let result = replaceBundle(model, rename: rename(failing: failing))

            XCTAssertNotNil(result.error)
            XCTAssertFalse(result.error is ExportFolder.OldFolderMovedError)
            XCTAssertEqual(try contents(of: show), before)
            XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(result.staging).path))
        }
    }

    func test_write_whenTheOldFolderCannotBePutBack_keepsItAndSaysWhere() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let before = try contents(of: show)

        let result = replaceBundle(model, rename: rename(failing: [1, 3, 4]))

        let error = try XCTUnwrap(result.error as? ExportFolder.OldFolderMovedError)
        XCTAssertFalse(fileManager.fileExists(atPath: try XCTUnwrap(result.staging).path))
        XCTAssertEqual(try contents(of: error.location), before)
        XCTAssertEqual(ExportFolder.message(for: error)?.contains(error.location.path), true)
    }

    /// If the app is killed or the drive unplugged halfway, nothing can tell the user
    /// where the old folder is, so it must be easy to find.
    func test_write_onAVolumeThatCannotSwap_keepsTheOldFolderBesideTheNewOneMeanwhile() throws {
        let model = try makeBundle(files: ["1.mp4"])
        let before = try contents(of: show)
        // Left by an earlier interruption.
        let earlier = tempRoot.appendingPathComponent("Show (previous)", isDirectory: true)
        try fileManager.createDirectory(at: earlier, withIntermediateDirectories: true)
        let meanwhile = tempRoot.appendingPathComponent("Show (previous 2)", isDirectory: true)
        var call = 0
        var found: [String: Data]?

        let result = replaceBundle(model) { from, to, flags in
            call += 1
            if call == 1 {
                errno = ENOTSUP
                return -1
            }
            if call == 3 { found = try? self.contents(of: meanwhile) }
            return renamex_np(from, to, flags)
        }

        XCTAssertNil(result.error)
        XCTAssertEqual(found, before)
        XCTAssertFalse(fileManager.fileExists(atPath: meanwhile.path))
        XCTAssertTrue(fileManager.fileExists(atPath: earlier.path))
    }
}
