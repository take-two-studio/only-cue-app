import Foundation

/// Puts an exported folder in place without risking what is already there (#907).
///
/// The folder being replaced may hold the only copy of the media being exported:
/// a bundle opened on another Mac plays from its own `media/`. So the new folder
/// is finished in a temporary one first, and the old one is only given up for a
/// complete replacement. Shared by Export Bundle and the PotPlayer export.
enum ExportFolder {

    /// The folder name to suggest. A saved project is known by its file name.
    static func suggestedName(projectName: String, documentURL: URL?) -> String {
        if let documentURL { return documentURL.deletingPathExtension().lastPathComponent }
        return projectName.isEmpty ? String(localized: "Untitled") : projectName
    }

    /// Replacing the destination could delete files the user still needs.
    struct WouldLoseFilesError: Error {}

    /// Replacing the destination stopped halfway, and the old folder could not be put
    /// back. It is kept at `location`.
    struct OldFolderMovedError: Error {
        let location: URL
    }

    /// Renames a file, like `renamex_np`. Tests replace it to fail partway.
    typealias Rename = (_ from: String, _ to: String, _ flags: UInt32) -> Int32

    /// What to tell the user about `error`, or `nil` when it is not one of these.
    static func message(for error: Error) -> String? {
        switch error {
        case is WouldLoseFilesError:
            return String(localized: """
            This folder was not replaced, because that could delete files you still \
            need. Export again with a new name.
            """)
        case let error as OldFolderMovedError:
            return String(localized: """
            The folder could not be replaced or put back. Your old folder is safe at \
            \(error.location.path). Move it somewhere else before you export again.
            """)
        default:
            return nil
        }
    }

    /// Runs `contents` with a temporary folder URL named like `destination`, then
    /// moves the result to `destination`, replacing what is there. If anything
    /// throws, `destination` is left as it was, except for `OldFolderMovedError`.
    ///
    /// An existing folder is only replaced when that is safe:
    /// - no media is missing, as the missing files may be the ones inside it;
    /// - there is something to export, and nothing in the folder is locked;
    /// - no other open project is saved in it, or uses media in it that is not exported;
    /// - the exported media and the open project that are inside it end up at the
    ///   same path. The project finds them by path afterwards;
    /// - a project that is saved in the folder, or plays from it, loses no file in
    ///   it. Undo can bring back a removed clip, but not its media.
    ///
    /// - Parameters:
    ///   - documentURL: the file of the project being exported, if it is saved.
    ///   - openDocuments: the files of every open project.
    ///   - otherProjectsMedia: the media that the other open projects use. Only looked
    ///     up to replace a folder, as finding it takes time.
    static func write(
        layout: BundleLayout,
        to destination: URL,
        documentURL: URL?,
        openDocuments: [URL],
        otherProjectsMedia: @autoclosure () -> [URL] = [],
        fileManager: FileManager = .default,
        rename: Rename = { renamex_np($0, $1, $2) },
        contents: (URL) throws -> Void
    ) throws {
        // The swap cannot replace a symbolic link, only the folder it points to.
        let target = destination.resolvingSymlinksInPath()
        let replacing = fileManager.fileExists(atPath: target.path)
        // Also when the folder is gone: a project still open from there would overwrite
        // the export with its next save.
        let othersInside = openDocuments.contains {
            path(of: $0, inside: destination) != nil
                && resolvedPath($0) != documentURL.map(resolvedPath)
        }
        guard !othersInside else { throw WouldLoseFilesError() }
        if replacing {
            guard layout.missing.isEmpty, !layout.entries.isEmpty,
                  keeps(otherProjectsMedia(), of: target, layout: layout),
                  !holdsLockedItem(target, fileManager: fileManager)
            else { throw WouldLoseFilesError() }
        }

        // On the destination's volume, so putting the result in place is a move.
        let staging = try fileManager.url(
            for: .itemReplacementDirectory,
            in: .userDomainMask,
            appropriateFor: target.deletingLastPathComponent(),
            create: true
        )
        defer {
            // After a replacement this holds the old folder.
            removeAccessRules(in: staging, fileManager: fileManager)
            try? fileManager.removeItem(at: staging)
        }

        let finished = staging.appendingPathComponent(destination.lastPathComponent, isDirectory: true)
        do {
            // Copies keep the lock and access rules of the original, which could
            // block both the cleanup here and the next replacement.
            defer {
                unlockItems(in: finished, fileManager: fileManager)
                removeAccessRules(in: finished, fileManager: fileManager)
            }
            try contents(finished)
        }

        guard replacing else {
            try fileManager.moveItem(at: finished, to: target)
            inheritGroup(in: target, fileManager: fileManager)
            inheritAccessRules(in: target, scratch: staging, fileManager: fileManager)
            return
        }

        guard isSafeToReplace(target, with: finished, layout: layout, openDocuments: openDocuments, fileManager: fileManager)
        else { throw WouldLoseFilesError() }

        try swap(target, with: finished, fileManager: fileManager, rename: rename)
        inheritGroup(in: target, fileManager: fileManager)
        inheritAccessRules(in: target, scratch: staging, fileManager: fileManager)
    }

    // MARK: - Helpers

    /// Whether every file in `media` that is inside `old` is exported too.
    /// `isSafeToReplace` then makes sure that it keeps its path.
    private static func keeps(_ media: [URL], of old: URL, layout: BundleLayout) -> Bool {
        let exported = Set(layout.entries.map { resolvedPath($0.source) })
        return media.allSatisfy { path(of: $0, inside: old) == nil || exported.contains(resolvedPath($0)) }
    }

    /// Whether everything in `old` that is still in use has its place in `new`.
    private static func isSafeToReplace(
        _ old: URL,
        with new: URL,
        layout: BundleLayout,
        openDocuments: [URL],
        fileManager: FileManager
    ) -> Bool {
        func isKept(_ path: String) -> Bool {
            fileManager.fileExists(atPath: new.appendingPathComponent(path).path)
        }
        let keepsMedia = layout.entries.allSatisfy { entry in
            guard let path = path(of: entry.source, inside: old) else { return true }
            return (path as NSString).lastPathComponent == entry.destName && isKept(path)
        }
        let keepsDocument = openDocuments.compactMap { path(of: $0, inside: old) }.allSatisfy(isKept)
        guard keepsMedia, keepsDocument else { return false }

        let isInUse = (openDocuments + layout.entries.map(\.source)).contains { path(of: $0, inside: old) != nil }
        return !isInUse || !losesFiles(of: old, in: new, layout: layout, fileManager: fileManager)
    }

    /// Puts `new` where `old` is, and leaves `old` in the folder `new` was in. Only
    /// renames, which never copy or delete anything.
    private static func swap(_ old: URL, with new: URL, fileManager: FileManager, rename: Rename) throws {
        if rename(old.path, new.path, UInt32(RENAME_SWAP)) == 0 { return }

        // Some volumes, such as exFAT, cannot swap in one step. They only support a
        // rename without flags, which does not overwrite a folder that holds files.
        // The old folder waits beside the new one, not in the hidden temporary folder:
        // if the app is killed or the drive unplugged halfway, the user has to find it.
        let previous = unusedURL(beside: old, fileManager: fileManager)
        func move(_ from: URL, to destination: URL) throws {
            guard rename(from.path, destination.path, 0) != 0 else { return }
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
        try move(old, to: previous)
        do {
            try move(new, to: old)
        } catch {
            guard (try? move(previous, to: old)) != nil else { throw OldFolderMovedError(location: previous) }
            throw error
        }
        // Where `write` deletes it. If this fails, an extra copy stays behind.
        try? move(previous, to: new)
    }

    /// "Show (previous)" next to "Show", or "Show (previous 2)" when that is taken.
    private static func unusedURL(beside folder: URL, fileManager: FileManager) -> URL {
        let parent = folder.deletingLastPathComponent()
        var number = 1
        while true {
            let suffix = number == 1 ? " (previous)" : " (previous \(number))"
            let url = parent.appendingPathComponent(folder.lastPathComponent + suffix, isDirectory: true)
            if !fileManager.fileExists(atPath: url.path) { return url }
            number += 1
        }
    }

    /// The path without symbolic links. The system leaves them all in when the file does
    /// not exist, so this resolves the folders that do.
    private static func resolvedPath(_ url: URL) -> String {
        let parent = url.deletingLastPathComponent()
        guard !FileManager.default.fileExists(atPath: url.path), parent.path != url.path else {
            return url.resolvingSymlinksInPath().path
        }
        return (resolvedPath(parent) as NSString).appendingPathComponent(url.lastPathComponent)
    }

    /// `url`'s path relative to `folder`, or `nil` when it is not inside. Ignores
    /// case, as Mac volumes normally do.
    private static func path(of url: URL, inside folder: URL) -> String? {
        let base = resolvedPath(folder) + "/"
        let path = resolvedPath(url)
        guard path.lowercased().hasPrefix(base.lowercased()) else { return nil }
        return String(path.dropFirst(base.count))
    }

    /// Whether `old` holds a visible file that the export did not write again. A copy
    /// of media from outside the folder may get another name.
    private static func losesFiles(of old: URL, in new: URL, layout: BundleLayout, fileManager: FileManager) -> Bool {
        let files = fileManager.enumerator(
            at: old,
            includingPropertiesForKeys: [.isDirectoryKey],
            options: [.skipsHiddenFiles, .producesRelativePathURLs]
        )
        let mediaNames = Set(layout.entries.map { $0.destName.lowercased() })
        for case let file as URL in files ?? .init() {
            if (try? file.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true { continue }
            // The project file and bookmarks. Ignores case, as Mac volumes normally do.
            let isRewritten = !mediaNames.contains(file.lastPathComponent.lowercased())
                && fileManager.fileExists(atPath: new.appendingPathComponent(file.relativePath).path)
            let isKept = isRewritten || layout.entries.contains { entry in
                let source = resolvedPath(entry.source)
                if source == resolvedPath(file) { return true }
                // A clip that plays from outside the folder does not need the old copy.
                return path(of: entry.source, inside: old) == nil
                    && fileManager.contentsEqual(atPath: source, andPath: file.path)
            }
            if !isKept { return true }
        }
        return false
    }

    /// Whether the system would refuse to delete something in `folder`, which
    /// would leave the replacement half done.
    private static func holdsLockedItem(_ folder: URL, fileManager: FileManager) -> Bool {
        let keys: Set<URLResourceKey> = [.isUserImmutableKey, .isSystemImmutableKey, .isDirectoryKey, .isWritableKey]
        let inside = fileManager.enumerator(at: folder, includingPropertiesForKeys: Array(keys))?.compactMap { $0 as? URL } ?? []
        return ([folder] + inside).contains { url in
            guard let values = try? url.resourceValues(forKeys: keys) else { return false }
            let isLocked = values.isUserImmutable == true || values.isSystemImmutable == true
            return isLocked || (values.isDirectory == true && values.isWritable == false)
        }
    }

    private static func unlockItems(in folder: URL, fileManager: FileManager) {
        for case let url as URL in fileManager.enumerator(at: folder, includingPropertiesForKeys: nil) ?? .init() {
            try? fileManager.setAttributes([.immutable: false], ofItemAtPath: url.path)
        }
    }
}
