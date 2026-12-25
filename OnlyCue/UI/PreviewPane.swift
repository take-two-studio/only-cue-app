import AVFoundation
import SwiftUI

struct PreviewPane: View {

    @ObservedObject var document: CueListDocument
    let engine: PlayerEngine
    var selectedCueIDs: Set<Cue.ID> = []
    var onSelectCue: (Cue.ID) -> Void = { _ in }
    var onToggleCue: (Cue.ID) -> Void = { _ in }
    var editorMode: EditorMode = .cue
    var setEditorMode: (EditorMode) -> Void = { _ in }
    @Binding var lyricsCursor: LyricsAuthoringCursor
    /// The waveform's horizontal-zoom controller, owned by `DocumentView` and
    /// shared with the LTC strip so both stay zoom/scroll-synced (#669).
    var waveformZoom: WaveformZoomController
    /// Show-mode GO-by-type filter (#657): nil = All cues. When non-nil the
    /// notes overlay's "current cue" is the latest cue of that type at/before
    /// the playhead, matching what GO walks.
    var activeCueTypeID: CuePointType.ID?

    @Environment(\.stripedTimecode) private var stripedTimecode
    @Environment(\.ltcExcludedChannel) private var ltcExcludedChannel
    @AppStorage("showNotesOverlay") private var showNotesOverlay = false
    @AppStorage("showLyricsOverlay") private var showLyricsOverlay = false
    @AppStorage("showTimelineBreakdown") private var showTimelineBreakdown = false
    @AppStorage(NotesOverlayPreferences.storageKey) private var overlayPrefsData = NotesOverlayPreferences.defaultEncoded

    var body: some View {
        VStack(spacing: DS.Space.sm) {
            // Left-aligned switcher bar (Figma 318:1250 — EditorModeSwitcher at
            // x=16), not centered.
            HStack(spacing: 0) {
                EditorModeSwitcher(mode: editorMode, setMode: setEditorMode)
                Spacer(minLength: 0)
            }
            .padding(.leading, PreviewLayout.switcherLeadingInset)
            ZStack {
                DS.Color.surfaceSunken
                content
            }
            // Fill the center pane (Figma 318:1252 — the preview/waveform well
            // is the dominant vertical block, ~80% of the center height), so the
            // transport bar sits as a thin row beneath it rather than floating in
            // a large empty box.
            .frame(maxWidth: .infinity, minHeight: 180, maxHeight: .infinity)
            .clipShape(RoundedRectangle(cornerRadius: DS.Radius.sm))
            .overlay(alignment: .topLeading) {
                if let badgeText = ltcBadgeText {
                    ltcDetectedBadge(badgeText)
                        .padding(DS.Space.sm)
                }
            }
            .accessibilityIdentifier("previewPane")
            // Bottom stack — the Notes Overlay (when its position is bottom)
            // above the Lyrics HUD. The spec stacks notes above lyrics;
            // non-bottom Notes Overlay positions keep their own overlay below.
            .overlay(alignment: .bottom) {
                VStack(spacing: DS.Space.sm) {
                    if showNotesOverlay, overlayPrefs.position == .bottom {
                        notesOverlayCard
                    }
                    if showLyricsOverlay, let item = document.model.activeItem {
                        LyricsOverlayView(lyrics: item.lyrics, mediaSeconds: engine.currentTime)
                    }
                }
                .padding(.bottom, DS.Space.md)
            }
            .overlay(alignment: overlayAlignment) {
                if showNotesOverlay, overlayPrefs.position != .bottom {
                    notesOverlayCard
                        .padding(overlayPadding, DS.Space.md)
                }
            }
            // The waveform well is inset inside the full-width preview area
            // (Figma 318:1252/318:1253); the pane itself is edge-to-edge now that
            // mainPane drops its outer padding. This inset is shared with the LTC
            // strip (`PreviewLayout.trackHorizontalInset`) so their playheads
            // stay collinear (#663).
            .padding(.horizontal, PreviewLayout.trackHorizontalInset)
        }
        // Top breathing for the switcher bar (Figma 318:1250 centers it in a
        // 62pt bar) — needed now that mainPane has no outer padding.
        .padding(.top, DS.Space.md)
    }

    private var activeCue: Cue? {
        document.model.activeItem?.activeCue(at: engine.currentTime, typeID: activeCueTypeID)
    }

    private var notesOverlayCard: some View {
        NotesOverlayView(
            activeCue: activeCue,
            prefs: overlayPrefs,
            cueNumberLabel: activeCue.flatMap { $0.cueNumber.map(FadeTime.formatNumber) }
        )
    }

    private var overlayPrefs: NotesOverlayPreferences {
        NotesOverlayPreferences.decode(overlayPrefsData)
    }

    private var overlayAlignment: Alignment {
        switch overlayPrefs.position {
        case .top: .top
        case .center: .center
        case .bottom: .bottom
        }
    }

    private var overlayPadding: Edge.Set {
        switch overlayPrefs.position {
        case .top: .top
        case .center: []
        case .bottom: .bottom
        }
    }

    @ViewBuilder
    private var content: some View {
        if let item = document.model.activeItem {
            switch item.media.kind {
            case .video:
                videoContent(item: item)
            case .audio:
                audioContent(item: item)
            }
        } else {
            emptyPreviewPlaceholder
                .accessibilityIdentifier("emptyPreview")
        }
    }

    @ViewBuilder
    private func videoContent(item: MediaItem) -> some View {
        // Proportional split (Figma 318:1639): the video letterbox fills the top
        // and the waveform/timeline takes a ~26% band beneath it, rather than a
        // fixed 100pt that leaves the well mostly empty as the window grows.
        GeometryReader { proxy in
            VStack(spacing: 0) {
                videoPlayer
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                timelinePane(item: item)
                    .frame(height: PreviewLayout.videoTimelineHeight(
                        totalHeight: proxy.size.height,
                        breakdown: showTimelineBreakdown
                    ))
            }
        }
    }

    private func timelinePane(item: MediaItem) -> some View {
        TimelinePane(
            document: document,
            engine: engine,
            item: item,
            selectedCueIDs: selectedCueIDs,
            onSelectCue: onSelectCue,
            onToggleCue: onToggleCue,
            editorMode: editorMode,
            lyricsCursor: $lyricsCursor,
            waveformZoom: waveformZoom
        )
    }

    private var videoPlayer: some View {
        AVPlayerLayerView(player: engine.player)
            .accessibilityIdentifier("videoPreview")
    }

    @ViewBuilder
    private func audioContent(item: MediaItem) -> some View {
        timelinePane(item: item)
    }

    /// Clickable empty-preview placeholder — same notification path as the
    /// Import Media button + ⌘O so all three entry points converge on the
    /// same file picker. Wrapped in a `.plain` button style so the hit area
    /// fills the preview frame without macOS's default chrome competing with
    /// the icon-led layout.
    private var emptyPreviewPlaceholder: some View {
        Button {
            NotificationCenter.default.post(name: .importMediaRequested, object: nil)
        } label: {
            VStack(spacing: DS.Space.sm) {
                Image(systemName: "square.and.arrow.down")
                    .font(.largeTitle)
                    .foregroundStyle(DS.Color.textTertiary)
                Text("Import audio or video to preview")
                    .font(DS.Text.body)
                    .foregroundStyle(DS.Color.textSecondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .multilineTextAlignment(.center)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help("Import Media (⌘O)")
    }
}

extension PreviewPane {

    /// Small badge shown in the top-leading corner of the waveform well when
    /// the active clip has LTC detected on it, or a channel the user named is
    /// filtered (#864). Names the channel, whether it is muted, and the start
    /// timecode when one could be read.
    fileprivate var ltcBadgeText: String? {
        guard let channel = stripedTimecode?.ltcChannel ?? ltcExcludedChannel else { return nil }
        return LTCBadgeLabel.text(
            channel: channel,
            startTimecode: stripedTimecode?.anchorTimecode.displayString,
            isFiltered: ltcExcludedChannel != nil
                && document.model.activeItem?.playsOriginalSourceAudio == false
        )
    }

    fileprivate func ltcDetectedBadge(_ badgeText: String) -> some View {
        HStack(spacing: DS.Space.xs) {
            Image(systemName: "timecode")
                .font(DS.Text.monoSmall)
                .foregroundStyle(DS.Color.textSecondary)
            Text(badgeText)
                .font(DS.Text.monoSmall)
                .foregroundStyle(DS.Color.textSecondary)
        }
        .padding(.horizontal, DS.Space.sm)
        .padding(.vertical, DS.Space.xs)
        .background(DS.Color.panel.opacity(0.9))
        .clipShape(RoundedRectangle(cornerRadius: DS.Radius.sm))
        .accessibilityIdentifier("ltcDetectedBadge")
        .accessibilityLabel(badgeText)
        .help(badgeText)
    }
}
