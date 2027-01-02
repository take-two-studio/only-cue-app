import XCTest
@testable import OnlyCue

/// #683 Approach C — writes a plugin bundle's two files into a directory.
final class MA2PluginWriterTests: XCTestCase {

    func test_write_createsBothFilesWithContents() throws {
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("ma2plugin-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let bundle = MA2PluginBundle(
            luaFilename: "OnlyCue_X_PLUGIN.lua",
            lua: "-- lua",
            manifestFilename: "OnlyCue_X.xml",
            manifestXML: "<MA/>"
        )
        let urls = try MA2PluginWriter.write(bundle, toDirectory: dir)

        XCTAssertEqual(Set(urls.map(\.lastPathComponent)), ["OnlyCue_X_PLUGIN.lua", "OnlyCue_X.xml"])
        let lua = try String(contentsOf: dir.appendingPathComponent("OnlyCue_X_PLUGIN.lua"), encoding: .utf8)
        let xml = try String(contentsOf: dir.appendingPathComponent("OnlyCue_X.xml"), encoding: .utf8)
        XCTAssertEqual(lua, "-- lua")
        XCTAssertEqual(xml, "<MA/>")
    }

    /// Two songs can get the same file names, in two projects for example (#995).
    func test_filesToReplace_namesWhatIsThereAlready() throws {
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("ma2plugin-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let bundle = MA2PluginBundle(
            luaFilename: "OnlyCue_X 1_PLUGIN.lua", lua: "new", manifestFilename: "OnlyCue_X 1.xml", manifestXML: "new"
        )
        XCTAssertEqual(MA2PluginWriter.filesToReplace(by: bundle, in: dir), [])
        XCTAssertEqual(MA2PluginWriter.folder(dir, for: bundle) { _ in XCTFail("nothing to ask"); return false }, dir)

        try Data("other".utf8).write(to: dir.appendingPathComponent("OnlyCue_X 2.xml"))
        XCTAssertEqual(MA2PluginWriter.filesToReplace(by: bundle, in: dir), [])

        try Data("old".utf8).write(to: dir.appendingPathComponent(bundle.luaFilename))
        XCTAssertEqual(MA2PluginWriter.filesToReplace(by: bundle, in: dir), ["OnlyCue_X 1_PLUGIN.lua"])

        try MA2PluginWriter.write(bundle, toDirectory: dir)
        XCTAssertEqual(
            MA2PluginWriter.filesToReplace(by: bundle, in: dir), ["OnlyCue_X 1.xml", "OnlyCue_X 1_PLUGIN.lua"]
        )
        XCTAssertEqual(MA2PluginWriter.folder(dir, for: bundle) { _ in true }, dir)
        XCTAssertNil(MA2PluginWriter.folder(dir, for: bundle) { _ in false }, "what is there stays")
    }
}
