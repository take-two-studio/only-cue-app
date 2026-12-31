import Foundation

/// Access control lists and groups. An export is built away from its destination, so it
/// has the ones of the copied originals and the temporary folder instead of the ones its
/// new parent folder hands down.
extension ExportFolder {

    /// Removes the rules in `folder`, which can forbid deleting a file. Leaves the
    /// file a symbolic link points to alone.
    static func removeAccessRules(in folder: URL, fileManager: FileManager) {
        guard let empty = acl_init(0) else { return }
        defer { acl_free(UnsafeMutableRawPointer(empty)) }
        acl_set_link_np(folder.path, ACL_TYPE_EXTENDED, empty)
        for case let url as URL in fileManager.enumerator(at: folder, includingPropertiesForKeys: nil) ?? .init() {
            acl_set_link_np(url.path, ACL_TYPE_EXTENDED, empty)
        }
    }

    /// Gives `folder` and its contents the group of its parent folder, as the system does
    /// for what is created there. Fails quietly when the user is not in that group.
    static func inheritGroup(in folder: URL, fileManager: FileManager) {
        var parent = stat()
        guard stat(folder.deletingLastPathComponent().path, &parent) == 0 else { return }
        let owner = uid_t.max // Unchanged.
        for case let url as URL in fileManager.enumerator(at: folder, includingPropertiesForKeys: nil) ?? .init() {
            lchown(url.path, owner, parent.st_gid)
        }
        lchown(folder.path, owner, parent.st_gid)
    }

    /// Gives `folder` the rules it would have if it had been created where it is, so
    /// that a shared folder stays shared. The system works them out, from a stand-in
    /// for the parent folder made in `scratch`.
    static func inheritAccessRules(in folder: URL, scratch: URL, fileManager: FileManager) {
        guard let rules = acl_get_file(folder.deletingLastPathComponent().path, ACL_TYPE_EXTENDED) else { return }
        defer { acl_free(UnsafeMutableRawPointer(rules)) }

        let parent = scratch.appendingPathComponent("parent-\(UUID().uuidString)", isDirectory: true)
        let top = parent.appendingPathComponent("top", isDirectory: true)
        let innerFolder = top.appendingPathComponent("folder", isDirectory: true)
        let innerFile = top.appendingPathComponent("file")
        guard (try? fileManager.createDirectory(at: parent, withIntermediateDirectories: false)) != nil,
              acl_set_file(parent.path, ACL_TYPE_EXTENDED, rules) == 0,
              (try? fileManager.createDirectory(at: innerFolder, withIntermediateDirectories: true)) != nil,
              // `createFile` renames a temporary file, which a "deny delete" rule forbids.
              (try? Data().write(to: innerFile)) != nil
        else { return }

        // The contents first: a rule on the folder itself could forbid changing them.
        for case let url as URL in fileManager.enumerator(at: folder, includingPropertiesForKeys: [.isDirectoryKey]) ?? .init() {
            let isFolder = (try? url.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true
            copyAccessRules(from: isFolder ? innerFolder : innerFile, to: url)
        }
        copyAccessRules(from: top, to: folder)
    }

    private static func copyAccessRules(from source: URL, to url: URL) {
        guard let rules = acl_get_link_np(source.path, ACL_TYPE_EXTENDED) else { return }
        defer { acl_free(UnsafeMutableRawPointer(rules)) }
        acl_set_link_np(url.path, ACL_TYPE_EXTENDED, rules)
    }
}
