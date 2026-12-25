import AVFoundation
import SwiftUI

/// Identity for the waveform-resolve task. Keyed on the active item id AND its
/// bookmark so a relink — which mutates `media.bookmarkData` in place on the
/// same item id — still re-fires the resolve and refreshes the waveform,
/// instead of leaving it stuck on the spinner until the user toggles media
/// (#589).
struct WaveformSourceKey: Equatable {
    let itemID: MediaItem.ID?
    let bookmark: Data?
}

/// The waveform, or the per-type breakdown, for one media item. Separate from the
/// video so each can be placed on its own (#874).
struct TimelinePane: View {

    @ObservedObject var document: CueListDocument
    let engine: PlayerEngine
    let item: MediaItem
    var selectedCueIDs: Set<Cue.ID> = []
    var onSelectCue: (Cue.ID) -> Void = { _ in }
    var onToggleCue: (Cue.ID) -> Void = { _ in }
    var editorMode: EditorMode = .cue
    @Binding var lyricsCursor: LyricsAuthoringCursor
    /// Shared with the LTC strip so both stay zoom/scroll-synced (#669).
    var waveformZoom: WaveformZoomController

    @Environment(\.undoManager) private var undoManager
    @State private var waveformURL: URL?
    @AppStorage("showTimelineBreakdown") private var showTimelineBreakdown = false

    /// Re-resolves the waveform whenever the active item or its bookmark changes
    /// (the latter covers relink — same id, new bookmark) (#589).
    private var waveformSourceKey: WaveformSourceKey {
        WaveformSourceKey(
            itemID: document.model.activeItemID,
            bookmark: document.model.activeItem?.media.bookmarkData
        )
    }

    var body: some View {
        timeline
            .task(id: waveformSourceKey) { await resolveWaveformURL() }
    }

    /// The timeline area below/inside the preview: the per-Type breakdown lanes
    /// when `View → Show Timeline Breakdown` is on, otherwise the waveform view.
    /// The breakdown view needs no decoded audio (it positions markers off
    /// `media.duration`, which is in the model) — so it renders even while the
    /// waveform URL is still resolving or the media file is missing.
    @ViewBuilder private var timeline: some View {
        if showTimelineBreakdown {
            TimelineBreakdownView(
                cues: item.cues,
                types: document.model.cuePointTypes,
                duration: item.media.duration,
                selectedCueIDs: selectedCueIDs,
                onSelectCue: onSelectCue,
                onSeek: { time in Task { await engine.seek(to: time) } },
                onHideType: { typeId in
                    CueCommands.setCuePointTypeVisibility(id: typeId, to: false, document: document, undoManager: undoManager)
                },
                onShowType: { typeId in
                    CueCommands.setCuePointTypeVisibility(id: typeId, to: true, document: document, undoManager: undoManager)
                },
                onShowAllTypes: {
                    CueCommands.showAllCuePointTypes(document: document, undoManager: undoManager)
                },
                engine: engine
            )
            .accessibilityIdentifier("timelineBreakdownArea")
        } else if let url = waveformURL {
            waveform(for: url, item: item, withPlayhead: true)
                .accessibilityIdentifier(item.media.kind == .video ? "videoWaveform" : "audioWaveform")
        } else {
            placeholder("Loading…")
                .accessibilityIdentifier(item.media.kind == .video ? "videoPlaceholder" : "audioPlaceholder")
        }
    }

    private func waveform(for url: URL, item: MediaItem, withPlayhead: Bool = false) -> some View {
        waveformContainer(for: url, item: item, withPlayhead: withPlayhead)
            .id(url)
    }

    private func waveformContainer(for url: URL, item: MediaItem, withPlayhead: Bool) -> some View {
        WaveformContainer(
            asset: AVURLAsset(url: url),
            zoom: waveformZoom,
            cues: item.cues,
            tempoGrid: DerivedTempoGrid.from(cues: item.cues),
            resolveColorHex: { document.model.colorHex(for: $0) },
            selectedCueIDs: selectedCueIDs,
            onSelectCue: onSelectCue,
            onToggleCue: onToggleCue,
            onSeek: { time in Task { await engine.seek(to: time) } },
            onRetime: { cueId, newTime in
                CueCommands.retime(
                    cueId: cueId,
                    to: newTime,
                    document: document,
                    undoManager: undoManager
                )
            },
            onNudge: { ids, delta in
                CueCommands.nudgeCues(ids, by: delta, document: document, undoManager: undoManager)
            },
            engine: withPlayhead ? engine : nil,
            lyrics: item.lyrics,
            onSeekToLyric: { time in Task { await engine.seek(to: time) } },
            editorMode: editorMode,
            onRetimeLyric: { id, newTime in
                CueCommands.placeLyricLine(
                    id: id,
                    atMediaTime: newTime,
                    itemID: item.id,
                    document: document,
                    undoManager: undoManager
                )
            },
            onUnplaceLyric: { id in
                CueCommands.unplaceLyricLine(id: id, itemID: item.id, document: document, undoManager: undoManager)
            },
            onDeleteLyric: { id in
                CueCommands.deleteLyricLine(id: id, itemID: item.id, document: document, undoManager: undoManager)
            },
            ghostLyricLine: ghostLyricLine(for: item),
            onPlaceLyricAtMediaTime: { placeGhostLyric(atMediaTime: $0, item: item) }
        )
    }

    private func placeholder(_ message: String) -> some View {
        Text(message)
            .font(DS.Text.body)
            .foregroundStyle(DS.Color.textSecondary)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .multilineTextAlignment(.center)
    }

    private func resolveWaveformURL() async {
        waveformURL = nil
        guard let bookmarkData = document.model.activeItem?.media.bookmarkData else { return }
        let resolved = await Task.detached(priority: .userInitiated) {
            try? Bookmarks.resolve(bookmarkData)
        }.value
        if document.model.activeItem?.media.bookmarkData == bookmarkData {
            waveformURL = resolved?.url
        }
    }
}

/// Lyric-placement helpers. Split into an extension so the main `TimelinePane`
/// body stays under the SwiftLint `type_body_length` cap.
extension TimelinePane {

    /// Places the resolved cursor line at `mediaTime` and advances the cursor
    /// (click-to-drop). No-op when the queue is empty.
    fileprivate func placeGhostLyric(atMediaTime mediaTime: TimeInterval, item: MediaItem) {
        guard let targetID = ghostLyricLineID(for: item) else { return }
        CueCommands.placeLyricLine(
            id: targetID,
            atMediaTime: mediaTime,
            itemID: item.id,
            document: document,
            undoManager: undoManager
        )
        let remaining = document.model.activeItem?.lyrics.unplacedLines ?? []
        lyricsCursor.advance(afterPlacing: targetID, remainingUnplaced: remaining)
    }

    /// The id of the unplaced line the next placement gesture targets.
    fileprivate func ghostLyricLineID(for item: MediaItem) -> LyricLine.ID? {
        lyricsCursor.resolvedCursorID(unplaced: item.lyrics.unplacedLines)
    }

    /// The ghost line shown riding the cursor on the lane — only in Lyric mode.
    fileprivate func ghostLyricLine(for item: MediaItem) -> LyricLine? {
        guard editorMode.lyricsEditable, let id = ghostLyricLineID(for: item) else { return nil }
        return item.lyrics.unplacedLines.first { $0.id == id }
    }
}
