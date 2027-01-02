import AppKit
import SwiftUI

/// The projects that have a window. `NSDocumentController` only knows their files,
/// and an export must not delete media that another project plays (#907).
@MainActor
enum OpenProjects {

    private struct Entry {
        weak var document: CueListDocument?
        let directory: URL?
        weak var window: NSWindow?
        weak var miniPlayer: MiniPlayerController?

        @MainActor var isOnScreen: Bool {
            // The Mini Player is in every Space.
            miniPlayer?.isVisible == true || window.map { $0.isVisible && $0.isOnActiveSpace } == true
        }
    }

    private static var entries: [ObjectIdentifier: Entry] = [:]

    /// The project that last had the keyboard.
    private static weak var last: CueListDocument?

    /// The project the user is working in, for a menu command: the one whose window,
    /// sheet or Mini Player has the keyboard. With Settings or a monitor window in
    /// front, the one that had it last, or else the frontmost one. With several projects
    /// open and none on screen there is no such project: nobody would see what changes.
    static var front: CueListDocument? {
        let numbers = NSWindow.windowNumbers() ?? []
        return front(key: NSApp.keyWindow, ordered: numbers.compactMap { NSApp.window(withWindowNumber: $0.intValue) })
    }

    static func front(key: NSWindow?, ordered: [NSWindow]) -> CueListDocument? {
        if let document = owner(of: key)?.document { return document }
        if let last, entries[ObjectIdentifier(last)]?.isOnScreen == true { return last }
        if let document = ordered.lazy.compactMap({ owner(of: $0)?.document }).first { return document }
        let open = entries.values.compactMap(\.document)
        return open.count == 1 ? open.first : nil
    }

    static func windowBecameKey(_ window: NSWindow?) {
        if let document = owner(of: window)?.document { last = document }
    }

    private static func owner(of window: NSWindow?) -> Entry? {
        var root = window
        while let parent = root?.sheetParent { root = parent }
        guard let root else { return nil }
        return entries.values.first { $0.window === root || $0.miniPlayer?.configuredPanel === root }
    }

    /// - Parameter directory: where the project is saved, if it is. A bundle's media
    ///   is found from there.
    static func add(
        _ document: CueListDocument,
        directory: URL?,
        window: NSWindow? = nil,
        miniPlayer: MiniPlayerController? = nil
    ) {
        entries[ObjectIdentifier(document)] = Entry(
            document: document, directory: directory, window: window, miniPlayer: miniPlayer
        )
        if window?.isKeyWindow == true { last = document }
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
        let window: ObjectIdentifier?
    }

    let document: CueListDocument
    let directory: URL?
    let window: NSWindow?
    let miniPlayer: MiniPlayerController

    private var project: Project {
        Project(id: ObjectIdentifier(document), directory: directory, window: window.map(ObjectIdentifier.init))
    }

    func body(content: Content) -> some View {
        content
            .onChange(of: project, initial: true) { old, new in
                if old.id != new.id { OpenProjects.remove(old.id) }
                OpenProjects.add(document, directory: directory, window: window, miniPlayer: miniPlayer)
            }
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { note in
                OpenProjects.windowBecameKey(note.object as? NSWindow)
            }
            // Not `onDisappear`: a window hidden for the Mini Player is still open.
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.willCloseNotification)) { note in
                guard let window, note.object as? NSWindow === window else { return }
                OpenProjects.remove(ObjectIdentifier(document))
            }
    }
}

extension View {
    func registeredAsOpenProject(
        _ document: CueListDocument,
        directory: URL?,
        window: NSWindow?,
        miniPlayer: MiniPlayerController
    ) -> some View {
        modifier(OpenProjectRegistration(
            document: document, directory: directory, window: window, miniPlayer: miniPlayer
        ))
    }
}
