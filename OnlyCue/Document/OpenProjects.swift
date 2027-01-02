import SwiftUI

/// The projects that have a window. `NSDocumentController` only knows their files,
/// and an export must not delete media that another project plays (#907).
@MainActor
enum OpenProjects {

    private struct Entry {
        weak var document: CueListDocument?
        let directory: URL?
    }

    private static var entries: [ObjectIdentifier: Entry] = [:]

    /// The project that last had the keyboard, in its window or its Mini Player.
    static weak var front: CueListDocument?

    /// - Parameter directory: where the project is saved, if it is. A bundle's media
    ///   is found from there.
    static func add(_ document: CueListDocument, directory: URL?) {
        entries[ObjectIdentifier(document)] = Entry(document: document, directory: directory)
    }

    static func remove(_ id: ObjectIdentifier) {
        entries[id] = nil
    }

    /// The media files that projects other than `document` use, where they can be found.
    /// - Parameter files: the saved files of those projects. They cover a project whose
    ///   window has not been shown yet, such as a restored tab in the background.
    static func media(besides document: CueListDocument, files: [URL]) -> [URL] {
        let shown = entries.values.compactMap { entry -> (items: [MediaItem], directory: URL?)? in
            guard let other = entry.document, other !== document else { return nil }
            return (other.model.items, entry.directory)
        }
        let saved = files.compactMap { file -> (items: [MediaItem], directory: URL?)? in
            guard let data = try? Data(contentsOf: file),
                  let model = try? CueListDocument.decodeModel(from: data) else { return nil }
            return (model.items, file.deletingLastPathComponent())
        }
        return (shown + saved).flatMap { project in
            project.items.compactMap { locate($0.media, directory: project.directory) }
        }
    }

    /// Where playback would find the file (`MediaImporter.loadActive`). Does not connect
    /// to a server for it: a file that is offline is not in a folder being replaced.
    private static func locate(_ media: MediaReference, directory: URL?) -> URL? {
        if let url = try? Bookmarks.resolveWithoutMounting(media.bookmarkData),
           FileManager.default.fileExists(atPath: url.path) {
            return url
        }
        return MediaRelocator.firstExisting(MediaRelocator.candidateURLs(
            bookmark: media.bookmarkData,
            displayName: media.displayName,
            bundlePath: media.bundlePath,
            documentDirectory: directory
        ))
    }
}

/// Keeps `OpenProjects` up to date for one window. Reverting can give the window
/// another document, and saving can move it.
private struct OpenProjectRegistration: ViewModifier {

    private struct Project: Equatable {
        let id: ObjectIdentifier
        let directory: URL?
    }

    let document: CueListDocument
    let directory: URL?
    let window: NSWindow?

    func body(content: Content) -> some View {
        content
            .onChange(of: Project(id: ObjectIdentifier(document), directory: directory), initial: true) { old, new in
                if old.id != new.id { OpenProjects.remove(old.id) }
                OpenProjects.add(document, directory: directory)
            }
            // Not `onDisappear`: a window hidden for the Mini Player is still open.
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.willCloseNotification)) { note in
                guard let window, note.object as? NSWindow === window else { return }
                OpenProjects.remove(ObjectIdentifier(document))
            }
    }
}

extension View {
    func registeredAsOpenProject(_ document: CueListDocument, directory: URL?, window: NSWindow?) -> some View {
        modifier(OpenProjectRegistration(document: document, directory: directory, window: window))
    }
}
