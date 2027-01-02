import AppKit
import SwiftUI

/// The lyrics module: a paste box, the unplaced-line queue (cursor
/// highlighted), the placed lines with editable text, and the offset control.
/// All mutation routes through `CueCommands`. Editable in Lyric mode only
/// (ADR-023).
struct LyricsInspectorPane: View {

    @ObservedObject var document: CueListDocument
    let engine: PlayerEngine
    @Binding var lyricsCursor: LyricsAuthoringCursor
    var editorMode: EditorMode = .lyric
    @Environment(\.undoManager) private var undoManager

    private var item: MediaItem? { document.model.activeItem }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let item {
                if editorMode.lyricsEditable { offsetControl(item: item) }
                ScrollView {
                    VStack(alignment: .leading, spacing: 10) {
                        queueSection(item: item)
                        placedSection(item: item)
                    }
                }
                if editorMode.lyricsEditable {
                    pasteButton(item: item)
                } else {
                    ReadOnlyFooter(mode: editorMode)
                }
            } else {
                Text("Import a media item to add lyrics.")
                    .foregroundStyle(.secondary)
            }
        }
        .padding(10)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .accessibilityIdentifier("lyricsInspectorPane")
    }

    /// The total shown in the module header.
    static func lineCountText(for count: Int) -> String {
        count == 1 ? "1 line" : "\(count) lines"
    }

    private func offsetControl(item: MediaItem) -> some View {
        LyricsOffsetControl(
            offsetSeconds: item.lyrics.offsetSeconds,
            playhead: { engine.currentTime },
            onCommit: { newOffset in
                CueCommands.setLyricsOffset(
                    newOffset,
                    itemID: item.id,
                    document: document,
                    undoManager: undoManager
                )
            }
        )
        .font(.caption)
    }

    @ViewBuilder
    private func queueSection(item: MediaItem) -> some View {
        let unplaced = item.lyrics.unplacedLines
        Text("Unplaced · Next to place")
            .dsSectionHeader()
            .accessibilityIdentifier("lyricsUnplacedSectionCaption")
        if unplaced.isEmpty {
            Text("All lines are placed.").font(.caption).foregroundStyle(.secondary)
        } else {
            let cursorID = lyricsCursor.resolvedCursorID(unplaced: unplaced)
            ForEach(unplaced) { line in
                queueRow(line: line, isCursor: line.id == cursorID)
            }
        }
    }

    /// One unplaced-queue row. The next-to-place (cursor) row gets the Figma
    /// treatment (`318:1369`): the `selection` tint, a 2 pt leading cursor bar,
    /// and semibold primary text; the rest are quiet secondary text.
    private func queueRow(line: LyricLine, isCursor: Bool) -> some View {
        HStack(spacing: DS.Space.sm) {
            RoundedRectangle(cornerRadius: 1)
                .fill(isCursor ? DS.Color.textPrimary : Color.clear)
                .frame(width: 2, height: 13)
            Text(line.text.isEmpty ? "\u{266A}" : line.text)
                .font(isCursor ? DS.Text.body.weight(.semibold) : DS.Text.body)
                .foregroundStyle(isCursor ? DS.Color.textPrimary : DS.Color.textSecondary)
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(
            RoundedRectangle(cornerRadius: DS.Radius.sm)
                .fill(isCursor ? DS.Color.selection : Color.clear)
        )
        .contentShape(Rectangle())
        .onTapGesture { if editorMode.lyricsEditable { lyricsCursor.select(line.id) } }
        .accessibilityIdentifier("lyricsQueueRow-\(line.id.uuidString)")
    }

    @ViewBuilder
    private func placedSection(item: MediaItem) -> some View {
        let placed = item.lyrics.placedLines
        let currentID = item.lyrics.activeLine(atMediaSeconds: engine.currentTime)?.id
        Text("Placed")
            .dsSectionHeader()
            .accessibilityIdentifier("lyricsPlacedSectionCaption")
        ForEach(placed) { line in
            LyricsInspectorRow(
                line: line,
                isCurrent: line.id == currentID,
                isEditable: editorMode.lyricsEditable,
                onCommitText: { newText in commitText(line.id, newText, item: item) }
            )
        }
    }

    /// Replaces one line's text, routing through the command seam. Called when a
    /// placed row's text field commits (submit or focus loss).
    private func commitText(_ id: LyricLine.ID, _ newText: String, item: MediaItem) {
        guard let index = item.lyrics.lines.firstIndex(where: { $0.id == id }) else { return }
        var lines = item.lyrics.lines
        lines[index].text = newText
        CueCommands.setLyricLines(lines, itemID: item.id, document: document, undoManager: undoManager)
    }

    private func pasteButton(item: MediaItem) -> some View {
        Button("Paste Lyrics from Clipboard") {
            guard let text = NSPasteboard.general.string(forType: .string) else { return }
            CueCommands.pasteLyrics(
                plainText: text,
                itemID: item.id,
                document: document,
                undoManager: undoManager
            )
            lyricsCursor.select(nil)
        }
        .accessibilityIdentifier("lyricsInspectorPaste")
    }
}

/// One placed-line row: a read-only timestamp plus an editable text field that
/// commits on submit / focus loss (spec §6 — placed lines have editable text).
private struct LyricsInspectorRow: View {
    let line: LyricLine
    /// True when this is the line whose interval contains the current playhead.
    /// Drives the audit §8.1 "Now playing" emphasis: brand-tinted background,
    /// indigo cue-mark color, and a heavier body font weight.
    var isCurrent: Bool = false
    var isEditable = true
    let onCommitText: (String) -> Void

    @State private var text: String = ""
    @FocusState private var focused: Bool

    var body: some View {
        HStack(spacing: 6) {
            Text(LyricsTimeFormat.clockString(line.time ?? 0))
                .font(DS.Text.monoSmall) // Figma 318:1490 — DS mono token for timecode consistency
                .foregroundStyle(isCurrent ? DS.Color.cueIndigo : DS.Color.textSecondary)
                // Single line, always: the width metric fits the rendered clock
                // string but with sub-pixel slack, so lineLimit(1) makes the
                // no-wrap invariant hold regardless of font-metric rounding (#615).
                .lineLimit(1)
                // Fixed timestamp column so every lyric text shares one left
                // edge (Figma 318:1490). Width comes from the shared metric —
                // a 62pt literal was narrower than the rendered 10-glyph
                // clock string, wrapping every timestamp to two lines (#615).
                .frame(width: LyricsInspectorMetrics.timestampColumnWidth, alignment: .leading)
            TextField("lyric line", text: $text)
                .focused($focused)
                .focusedValue(\.editingCueField, true)
                .onExitCommand {
                    text = line.text
                    focused = false
                }
                .font(isCurrent ? DS.Text.body.weight(.semibold) : DS.Text.body)
                .foregroundStyle(isCurrent ? DS.Color.textPrimary : DS.Color.textPrimary)
                .disabled(!isEditable)
                .onSubmit { onCommitText(text) }
                .onChange(of: focused) { _, isFocused in if !isFocused { onCommitText(text) } }
        }
        .padding(.horizontal, isCurrent ? 6 : 0)
        .padding(.vertical, isCurrent ? 3 : 0)
        .background(
            RoundedRectangle(cornerRadius: 4)
                .fill(isCurrent ? DS.Color.cueIndigo.opacity(0.12) : Color.clear)
        )
        .animation(.easeOut(duration: 0.15), value: isCurrent)
        .onAppear { text = line.text }
        .onChange(of: line.text) { _, newText in
            // Resync when the model changes underneath us (undo/redo) while the
            // field is not being edited — mirrors LyricsOffsetControl.
            if !focused { text = newText }
        }
        .accessibilityIdentifier("lyricsPlacedRow-\(line.id.uuidString)")
        .accessibilityAddTraits(isCurrent ? .isSelected : [])
    }
}
