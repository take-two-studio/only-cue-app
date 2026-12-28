import Foundation

/// Pure planner for Export Bundle (#640): decides the `media/` folder layout for
/// a set of media items whose source files have already been located. Dedupes
/// files shared by multiple items, renames name collisions deterministically,
/// assigns each item its `bundlePath` (`media/<name>`), and lists the items
/// whose file couldn't be located (for the option-C warning). Pure — the impure
/// resolve/copy/write happens in the export action.
struct BundleLayout: Equatable {

    struct Source: Equatable {
        let id: MediaItem.ID
        let name: String
        let url: URL?
    }

    struct Entry: Equatable {
        let source: URL
        let destName: String
        var itemIDs: [MediaItem.ID]
    }

    /// One entry per unique source file; the file is copied to `media/<destName>`.
    let entries: [Entry]
    /// Each resolvable item's `bundlePath`, e.g. `"media/Intro.wav"`.
    let bundlePathByItem: [MediaItem.ID: String]
    /// Items whose source URL was nil (couldn't be located) — the option-C list.
    let missing: [MediaItem.ID]

    /// - Parameter uniqueStems: also keep names apart without their extension,
    ///   ignoring case, for an export that writes a `<stem>.pbf` beside each file.
    /// - Parameter folder: where the files will end up. A source already there keeps
    ///   its name, so a project playing from the folder being replaced does not find
    ///   another clip's audio at the old path (#907).
    static func plan(_ sources: [Source], uniqueStems: Bool = false, keepingNamesIn folder: URL? = nil) -> Self {
        var entries: [Entry] = []
        var bundlePathByItem: [MediaItem.ID: String] = [:]
        var missing: [MediaItem.ID] = []
        // Keyed by the real file, which several paths can lead to.
        var indexBySource: [URL: Int] = [:]
        var usedNames: Set<String> = []

        var keptNames: [URL: String] = [:]
        if let folder = folder?.resolvingSymlinksInPath().path {
            for url in sources.compactMap(\.url) {
                let resolved = url.resolvingSymlinksInPath()
                let name = resolved.lastPathComponent
                if resolved.deletingLastPathComponent().path == folder,
                   claim(name, uniqueStems: uniqueStems, used: &usedNames) {
                    keptNames[resolved] = name
                }
            }
        }

        for source in sources {
            guard let url = source.url else {
                missing.append(source.id)
                continue
            }
            let file = url.resolvingSymlinksInPath()
            if let idx = indexBySource[file] {
                entries[idx].itemIDs.append(source.id)
                bundlePathByItem[source.id] = "media/" + entries[idx].destName
            } else {
                let destName = keptNames[file] ?? uniqueName(source.name, uniqueStems: uniqueStems, used: &usedNames)
                indexBySource[file] = entries.count
                entries.append(Entry(source: url, destName: destName, itemIDs: [source.id]))
                bundlePathByItem[source.id] = "media/" + destName
            }
        }
        return Self(entries: entries, bundlePathByItem: bundlePathByItem, missing: missing)
    }

    /// Takes `name` if it is still free.
    private static func claim(_ name: String, uniqueStems: Bool, used: inout Set<String>) -> Bool {
        let key = uniqueStems ? (name as NSString).deletingPathExtension.lowercased() : name
        return used.insert(key).inserted
    }

    /// A `media/`-unique filename, suffixing `-2`, `-3`, … before the extension
    /// on collision. Deterministic in input order.
    private static func uniqueName(_ name: String, uniqueStems: Bool, used: inout Set<String>) -> String {
        if claim(name, uniqueStems: uniqueStems, used: &used) { return name }
        let ns = name as NSString
        let stem = ns.deletingPathExtension
        let ext = ns.pathExtension
        var suffix = 2
        while true {
            let candidate = ext.isEmpty ? "\(stem)-\(suffix)" : "\(stem)-\(suffix).\(ext)"
            if claim(candidate, uniqueStems: uniqueStems, used: &used) { return candidate }
            suffix += 1
        }
    }
}
