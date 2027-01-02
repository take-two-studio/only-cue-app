import Foundation

/// Writes an `MA2PluginBundle`'s two files into a user-chosen directory
/// (#683, Approach C). Pure filesystem — the open panel picks the directory.
enum MA2PluginWriter {

    /// `folder`, unless files there would be replaced and `confirm` refuses.
    static func folder(_ folder: URL, for bundle: MA2PluginBundle, confirm: ([String]) -> Bool) -> URL? {
        let existing = filesToReplace(by: bundle, in: folder)
        return existing.isEmpty || confirm(existing) ? folder : nil
    }

    /// The names of the files in `directory` that `write` would replace (#995).
    static func filesToReplace(by bundle: MA2PluginBundle, in directory: URL) -> [String] {
        [bundle.manifestFilename, bundle.luaFilename].filter {
            FileManager.default.fileExists(atPath: directory.appendingPathComponent($0).path)
        }
    }

    @discardableResult
    static func write(_ bundle: MA2PluginBundle, toDirectory directory: URL) throws -> [URL] {
        let luaURL = directory.appendingPathComponent(bundle.luaFilename)
        let xmlURL = directory.appendingPathComponent(bundle.manifestFilename)
        try bundle.lua.write(to: luaURL, atomically: true, encoding: .utf8)
        try bundle.manifestXML.write(to: xmlURL, atomically: true, encoding: .utf8)
        return [luaURL, xmlURL]
    }
}
