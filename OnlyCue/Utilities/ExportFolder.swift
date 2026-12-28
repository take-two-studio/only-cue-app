import Foundation

/// Puts an exported folder in place without risking what is already there (#907).
///
/// The folder being replaced may hold the only copy of the media being exported:
/// a bundle opened on another Mac plays from its own `media/`. So the new folder
/// is finished in a temporary one first, and the old one is only given up for a
/// complete replacement. Shared by Export Bundle and the PotPlayer export.
enum ExportFolder {

    /// Replacing the destination could delete files the user still needs.
    struct WouldLoseFilesError: Error {}

    static var wouldLoseFilesMessage: String {
        String(localized: """
        This folder was not replaced, because that could delete files you still \
        need. Export again with a new name.
        """)
    }

    /// Runs `contents` with a temporary folder URL named like `destination`, then
    /// moves the result to `destination`, replacing what is there. If anything
    /// throws, `destination` is left as it was.
    ///
    /// An existing folder is only replaced when that is safe:
    /// - no media is missing, as the missing files may be the ones inside it;
    /// - there is something to export, and nothing in the folder is locked;
    /// - no other open project is saved in it;
    /// - the exported media and the open project that are inside it end up at the
    ///   same path. The project finds them by path afterwards;
    /// - a project that is saved in the folder, or plays from it, loses no file in
    ///   it. Undo can bring back a removed clip, but not its media.
    ///
    /// - Parameters:
    ///   - documentDirectory: where the project being exported is saved, if it is.
    ///   - openDocuments: the files of every open project.
    static func write(
        layout: BundleLayout,
        to destination: URL,
        documentDirectory: URL?,
        openDocuments: [URL],
        fileManager: FileManager = .default,
        contents: (URL) throws -> Void
    ) throws {
        // The swap cannot replace a symbolic link, only the folder it points to.
        let target = destination.resolvingSymlinksInPath()
        let replacing = fileManager.fileExists(atPath: target.path)
        if replacing {
            let othersInside = openDocuments.contains {
                path(of: $0, inside: destination) != nil
                    && resolvedPath($0.deletingLastPathComponent()) != documentDirectory.map(resolvedPath)
            }
            guard layout.missing.isEmpty, !layout.entries.isEmpty, !othersInside,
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
            // After a swap this holds the old folder.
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
            return
        }

        func isKept(_ path: String) -> Bool {
            fileManager.fileExists(atPath: finished.appendingPathComponent(path).path)
        }
        let keepsMedia = layout.entries.allSatisfy { entry in
            guard let path = path(of: entry.source, inside: destination) else { return true }
            return (path as NSString).lastPathComponent == entry.destName && isKept(path)
        }
        let keepsDocument = openDocuments.compactMap { path(of: $0, inside: destination) }.allSatisfy(isKept)
        guard keepsMedia, keepsDocument else { throw WouldLoseFilesError() }

        let isInUse = (openDocuments + layout.entries.map(\.source)).contains { path(of: $0, inside: destination) != nil }
        if isInUse, losesFiles(of: target, in: finished, layout: layout, fileManager: fileManager) {
            throw WouldLoseFilesError()
        }

        try swap(target, with: finished, fileManager: fileManager)
    }

    // MARK: - Helpers

    /// The system swaps the folders, then deletes the old one. When only the
    /// deletion failed, the export is complete.
    private static func swap(_ old: URL, with new: URL, fileManager: FileManager) throws {
        let newFolder = fileNumber(of: new, fileManager: fileManager)
        do {
            _ = try fileManager.replaceItemAt(old, withItemAt: new)
        } catch {
            guard let newFolder, fileNumber(of: old, fileManager: fileManager) == newFolder else { throw error }
        }
    }

    private static func resolvedPath(_ url: URL) -> String {
        url.resolvingSymlinksInPath().path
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

    private static func fileNumber(of url: URL, fileManager: FileManager) -> Int? {
        (try? fileManager.attributesOfItem(atPath: url.path))?[.systemFileNumber] as? Int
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

    /// Removes access control lists, which can forbid deleting a file. Leaves the
    /// file a symbolic link points to alone.
    private static func removeAccessRules(in folder: URL, fileManager: FileManager) {
        guard let empty = acl_init(0) else { return }
        defer { acl_free(UnsafeMutableRawPointer(empty)) }
        acl_set_link_np(folder.path, ACL_TYPE_EXTENDED, empty)
        for case let url as URL in fileManager.enumerator(at: folder, includingPropertiesForKeys: nil) ?? .init() {
            acl_set_link_np(url.path, ACL_TYPE_EXTENDED, empty)
        }
    }
}
