import Foundation

@MainActor
extension CueCommands {

    /// Replace the project's timecode settings (the SMPTE framerate), undoably. A
    /// no-op when the value is unchanged, so committing on every editor keystroke
    /// is cheap.
    ///
    /// Start timecodes are stored as frame counts, so a new rate rewrites them to
    /// keep the `HH:MM:SS:FF` the user typed (#914).
    static func setProjectTimecodeSettings(
        _ settings: ProjectTimecodeSettings,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        let previous = document.model.timecodeSettings
        guard previous != settings else { return }

        let starts = document.model.items.map { item in
            Timecode(frameCount: item.startTimecodeFrames, rate: previous.framerate)
                .converted(to: settings.framerate)
                .frameCount
        }
        apply(settings, startFrames: starts, document: document, undoManager: undoManager)
    }

    /// Undo passes back the exact frames it replaced: converting again could not
    /// recover a frame number the other rate does not have.
    private static func apply(
        _ settings: ProjectTimecodeSettings,
        startFrames: [Int],
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        let previous = document.model.timecodeSettings
        let previousStarts = document.model.items.map(\.startTimecodeFrames)

        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        var model = document.model
        model.timecodeSettings = settings
        for (index, frames) in zip(model.items.indices, startFrames) {
            model.items[index].startTimecodeFrames = frames
        }
        document.model = model
        undoManager?.registerUndo(withTarget: document) { doc in
            Self.apply(previous, startFrames: previousStarts, document: doc, undoManager: undoManager)
        }
        undoManager?.setActionName("Change Timecode Settings")
    }

    /// Set a media item's start timecode (in frames since `00:00:00:00` at the
    /// project framerate), undoably. Negative frames and unknown item IDs are
    /// no-ops that register no undo so spurious editor commits don't pollute
    /// the undo stack.
    static func setStartTimecode(
        itemID: MediaItem.ID,
        frames: Int,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard frames >= 0,
              let index = document.model.items.firstIndex(where: { $0.id == itemID }) else { return }
        let previous = document.model.items[index].startTimecodeFrames
        guard previous != frames else { return }

        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        document.model.items[index].startTimecodeFrames = frames
        undoManager?.registerUndo(withTarget: document) { doc in
            Self.setStartTimecode(itemID: itemID, frames: previous, document: doc, undoManager: undoManager)
        }
        undoManager?.setActionName("Change Start Timecode")
    }

    /// Toggle the LTC mute flag for a specific item, undoably. When muted, the
    /// LTC output channel emits silence while this item is the active media;
    /// the encoder keeps running so unmute is instant. No-op when the value is
    /// unchanged or the item ID is unknown.
    static func setLTCMuted(
        itemID: MediaItem.ID,
        muted: Bool,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard let index = document.model.items.firstIndex(where: { $0.id == itemID }) else { return }
        let previous = document.model.items[index].ltcMuted
        guard previous != muted else { return }

        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        document.model.items[index].ltcMuted = muted
        undoManager?.registerUndo(withTarget: document) { doc in
            Self.setLTCMuted(itemID: itemID, muted: previous, document: doc, undoManager: undoManager)
        }
        undoManager?.setActionName(muted ? "Mute LTC" : "Unmute LTC")
    }

    /// Toggle the per-clip source-audio mode flag, undoably. When
    /// `playsOriginal` is `true` the clip plays its original source audio
    /// (timecode channel audible); when `false` (the default) the detected
    /// timecode channel is muted so only music is heard. No-op when the value
    /// is unchanged or the item ID is unknown.
    static func setPlaysOriginalSourceAudio(
        itemID: MediaItem.ID,
        playsOriginal: Bool,
        document: CueListDocument,
        undoManager: UndoManager?
    ) {
        guard let index = document.model.items.firstIndex(where: { $0.id == itemID }) else { return }
        let previous = document.model.items[index].playsOriginalSourceAudio
        guard previous != playsOriginal else { return }

        undoManager?.beginUndoGrouping()
        defer { undoManager?.endUndoGrouping() }

        document.model.items[index].playsOriginalSourceAudio = playsOriginal
        undoManager?.registerUndo(withTarget: document) { doc in
            Self.setPlaysOriginalSourceAudio(itemID: itemID, playsOriginal: previous, document: doc, undoManager: undoManager)
        }
        undoManager?.setActionName(playsOriginal ? "Play Original Source Audio" : "Play Music Only")
    }
}
