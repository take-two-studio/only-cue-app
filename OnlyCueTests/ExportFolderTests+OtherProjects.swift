import XCTest
@testable import OnlyCue

// MARK: - Other open projects

extension ExportFolderTests {

    /// A project with one clip that plays from outside `Show/`.
    private func makeProjectElsewhere() throws -> (model: ProjectModel, layout: BundleLayout) {
        var model = try makeBundle(files: ["1.mp4", "2.mp4"])
        model.items.removeLast()
        let original = tempRoot.appendingPathComponent("song.mp4")
        try Data("song".utf8).write(to: original)
        return (model, .plan([.init(id: model.items[0].id, name: "song.mp4", url: original)]))
    }

    private func export(_ layout: BundleLayout, _ model: ProjectModel, otherProjectsMedia: [URL]) throws {
        try ExportFolder.write(
            layout: layout,
            to: show,
            documentURL: nil,
            openDocuments: [],
            otherProjectsMedia: otherProjectsMedia
        ) { try BundleWriter.write(layout: layout, model: model, to: $0) }
    }

    /// Neither project is saved in the folder, but it holds the other one's only file.
    func test_write_whenAnotherProjectPlaysFromTheFolder_refusesToReplace() throws {
        let (model, layout) = try makeProjectElsewhere()
        let before = try contents(of: show)

        XCTAssertThrowsError(
            try export(layout, model, otherProjectsMedia: [show.appendingPathComponent("media/2.mp4")])
        ) { XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError) }

        XCTAssertEqual(try contents(of: show), before)
    }

    func test_write_whenAnotherProjectPlaysAFileThatIsKept_replacesTheFolder() throws {
        let model = try makeBundle(files: ["1.mp4"])

        try export(plan(model), model, otherProjectsMedia: [show.appendingPathComponent("media/1.mp4")])

        XCTAssertEqual(try contents(of: show)["media/1.mp4"], Data("1.mp4".utf8))
    }

    func test_write_whenAnotherProjectPlaysFromElsewhere_replacesTheFolder() throws {
        let (model, layout) = try makeProjectElsewhere()

        try export(layout, model, otherProjectsMedia: [tempRoot.appendingPathComponent("song.mp4")])

        XCTAssertEqual(try contents(of: show)["media/song.mp4"], Data("song".utf8))
    }

    /// Its folder was deleted, for example by a colleague. Its next save would silently
    /// overwrite the export.
    func test_write_whereAnotherOpenProjectWasSaved_refuses() throws {
        let (model, layout) = try makeProjectElsewhere()
        try fileManager.removeItem(at: show)

        XCTAssertThrowsError(
            try export(layout, model, to: show, openDocuments: [show.appendingPathComponent("Show.cuelist")])
        ) { XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError) }

        XCTAssertFalse(fileManager.fileExists(atPath: show.path))
    }

    /// The project's own folder was deleted while it was open.
    func test_write_whereTheProjectItselfWasSaved_exports() throws {
        let (model, layout) = try makeProjectElsewhere()
        try fileManager.removeItem(at: show)

        try export(
            layout,
            model,
            to: show,
            documentURL: show.appendingPathComponent("Show.cuelist"),
            openDocuments: [show.appendingPathComponent("Show.cuelist")]
        )

        XCTAssertEqual(try contents(of: show)["media/song.mp4"], Data("song".utf8))
    }

    /// Both were saved in the folder that is gone, and the export takes the other's name.
    func test_write_whereTheProjectAndAnotherWereSaved_refuses() throws {
        let (model, layout) = try makeProjectElsewhere()
        try fileManager.removeItem(at: show)
        let own = show.appendingPathComponent("b.cuelist")

        XCTAssertThrowsError(try export(
            layout, model, to: show, documentURL: own, openDocuments: [own, show.appendingPathComponent("Show.cuelist")]
        )) { XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError) }
    }

    /// The folder is gone, and the other project was opened by a path without the link.
    func test_write_throughALink_whereAnotherOpenProjectWasSaved_refuses() throws {
        let (model, layout) = try makeProjectElsewhere()
        try fileManager.removeItem(at: show)
        let link = tempRoot.appendingPathComponent("Link")
        try fileManager.createSymbolicLink(at: link, withDestinationURL: tempRoot)

        XCTAssertThrowsError(try export(
            layout, model, to: link.appendingPathComponent("Show"), openDocuments: [show.appendingPathComponent("Show.cuelist")]
        )) { XCTAssertTrue($0 is ExportFolder.WouldLoseFilesError) }
    }

    /// Finding the media of other projects can be slow.
    func test_write_toANewName_doesNotLookForTheMediaOfOtherProjects() throws {
        let (model, layout) = try makeProjectElsewhere()
        func media() -> [URL] {
            XCTFail("looked up")
            return []
        }

        try ExportFolder.write(
            layout: layout,
            to: tempRoot.appendingPathComponent("New"),
            documentURL: nil,
            openDocuments: [],
            otherProjectsMedia: media()
        ) { try BundleWriter.write(layout: layout, model: model, to: $0) }
    }
}

// MARK: - Finding the media of open projects

@MainActor
extension ExportFolderTests {

    private func makeProject(playing file: URL, bundlePath: String? = nil, canFindFile: Bool = true) throws -> CueListDocument {
        let document = CueListDocument()
        var media = MediaReference(
            displayName: file.lastPathComponent,
            kind: .video,
            duration: 1,
            bookmarkData: canFindFile ? try Bookmarks.create(for: file) : Data([9])
        )
        media.bundlePath = bundlePath
        document.model.items = [MediaItem(id: UUID(), media: media, cues: [])]
        return document
    }

    /// The test host can have projects of its own, so these look for certain names.
    private func names(besides document: CueListDocument, files: [URL] = []) -> [String] {
        OpenProjects.media(besides: document, files: files).map(\.lastPathComponent)
    }

    func test_openProjects_listsTheMediaOfTheOthers_untilTheyClose() throws {
        _ = try makeBundle(files: ["a.mp4", "b.mp4"])
        let media = show.appendingPathComponent("media")
        let exported = try makeProject(playing: media.appendingPathComponent("a.mp4"))
        let other = try makeProject(playing: media.appendingPathComponent("b.mp4"))
        OpenProjects.add(exported, directory: nil)
        OpenProjects.add(other, directory: nil)
        defer { OpenProjects.remove(ObjectIdentifier(exported)) }

        XCTAssertTrue(names(besides: exported).contains("b.mp4"))
        XCTAssertFalse(names(besides: exported).contains("a.mp4"))

        OpenProjects.remove(ObjectIdentifier(other))
        XCTAssertFalse(names(besides: exported).contains("b.mp4"))
    }

    /// A bundle from another Mac whose clip has not been selected yet.
    func test_openProjects_findsMediaByItsBundlePath() throws {
        _ = try makeBundle(files: ["c.mp4"])
        let other = try makeProject(
            playing: show.appendingPathComponent("media/c.mp4"), bundlePath: "media/c.mp4", canFindFile: false
        )
        OpenProjects.add(other, directory: show)
        defer { OpenProjects.remove(ObjectIdentifier(other)) }

        XCTAssertTrue(names(besides: CueListDocument()).contains("c.mp4"))
    }

    /// Its window has not been shown, so it is only known by its file.
    func test_openProjects_readsTheFileOfAProjectThatWasNotShown() throws {
        _ = try makeBundle(files: ["d.mp4"])
        let other = try makeProject(
            playing: show.appendingPathComponent("media/d.mp4"), bundlePath: "media/d.mp4", canFindFile: false
        )
        let file = show.appendingPathComponent("Show.cuelist")
        try CueListDocument.encodeModel(other.model).write(to: file)

        XCTAssertTrue(names(besides: CueListDocument(), files: [file]).contains("d.mp4"))
    }
}
