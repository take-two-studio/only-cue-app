import Foundation

/// The file I/O for Export Bundle (#640): given a planned `BundleLayout`, create
/// `media/`, copy each unique source file in, and write the `.cuelist` with
/// `bundlePath` stamped onto every item. Split from `BundleExportAction` so the
/// I/O is integration-testable without NSSavePanel. `destination` must not
/// already exist — `ExportFolder` passes a temporary one and replaces any prior folder.
enum BundleWriter {

    /// - Parameter destination: the bundle folder being written, whose `media/`
    ///   files keep their names.
    static func layout(for sources: [BundleLayout.Source], in destination: URL) -> BundleLayout {
        BundleLayout.plan(sources, keepingNamesIn: mediaFolder(in: destination))
    }

    private static func mediaFolder(in bundle: URL) -> URL {
        bundle.appendingPathComponent("media", isDirectory: true)
    }

    /// The project file inside `bundle`, named after the folder.
    static func cuelistURL(in bundle: URL) -> URL {
        bundle.appendingPathComponent(bundle.lastPathComponent + ".cuelist")
    }

    static func write(
        layout: BundleLayout,
        model: ProjectModel,
        to destination: URL,
        fileManager: FileManager = .default
    ) throws {
        let mediaDir = mediaFolder(in: destination)
        try fileManager.createDirectory(at: mediaDir, withIntermediateDirectories: true)

        for entry in layout.entries {
            // The source may be a security-scoped bookmark URL; reading its bytes
            // (copyItem) needs scoped access started, like every other media-read
            // site (MediaImporter, MediaPreviewStrip, CueTempoDetect). A plain
            // fallback URL returns false and needs no bracket.
            let scoped = entry.source.startAccessingSecurityScopedResource()
            defer { if scoped { entry.source.stopAccessingSecurityScopedResource() } }
            // Copying a symbolic link would only copy the link, not the media.
            try fileManager.copyItem(
                at: entry.source.resolvingSymlinksInPath(),
                to: mediaDir.appendingPathComponent(entry.destName)
            )
        }

        var stamped = model
        stamped.items = model.items.map { item in
            var copy = item
            copy.media.bundlePath = layout.bundlePathByItem[item.id]
            return copy
        }

        try CueListDocument.encodeModel(stamped).write(to: cuelistURL(in: destination))
    }
}
