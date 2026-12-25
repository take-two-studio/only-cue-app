import SwiftUI

/// The notes, lyrics and LTC overlays. They sit on the video, or on the waveform
/// while no video is on screen.
struct PreviewOverlays: ViewModifier {

    let item: MediaItem
    let engine: PlayerEngine
    /// Show-mode GO-by-type filter (#657): nil = All cues. When set, the notes
    /// are those of the latest cue of that type, matching what GO walks.
    let activeCueTypeID: CuePointType.ID?
    /// A flag instead of leaving the modifier out, which would give the view
    /// under it a new identity and decode the waveform again.
    var isOn = true

    @Environment(\.stripedTimecode) private var stripedTimecode
    @Environment(\.ltcExcludedChannel) private var ltcExcludedChannel
    @AppStorage("showNotesOverlay") private var showNotesOverlay = false
    @AppStorage("showLyricsOverlay") private var showLyricsOverlay = false
    @AppStorage(NotesOverlayPreferences.storageKey) private var overlayPrefsData = NotesOverlayPreferences.defaultEncoded

    func body(content: Content) -> some View {
        content
            .overlay(alignment: .topLeading) {
                if isOn, let ltcBadgeText {
                    ltcDetectedBadge(ltcBadgeText)
                        .padding(DS.Space.sm)
                }
            }
            // Notes at the bottom share a stack with the lyrics, notes above.
            .overlay(alignment: .bottom) {
                VStack(spacing: DS.Space.sm) {
                    if isOn, showNotesOverlay, overlayPrefs.position == .bottom {
                        notesOverlayCard
                    }
                    if isOn, showLyricsOverlay {
                        LyricsOverlayView(lyrics: item.lyrics, mediaSeconds: engine.currentTime)
                    }
                }
                .padding(.bottom, DS.Space.md)
            }
            .overlay(alignment: overlayPrefs.position == .top ? .top : .center) {
                if isOn, showNotesOverlay, overlayPrefs.position != .bottom {
                    notesOverlayCard
                        .padding(.vertical, DS.Space.md)
                }
            }
    }

    private var notesOverlayCard: some View {
        let cue = item.activeCue(at: engine.currentTime, typeID: activeCueTypeID)
        return NotesOverlayView(
            activeCue: cue,
            prefs: overlayPrefs,
            cueNumberLabel: cue.flatMap { $0.cueNumber.map(FadeTime.formatNumber) }
        )
    }

    private var overlayPrefs: NotesOverlayPreferences {
        NotesOverlayPreferences.decode(overlayPrefsData)
    }

    /// Names the LTC channel, whether it is muted, and the start timecode when
    /// one could be read. Shown when the clip has LTC detected on it, or a
    /// channel the user named is filtered (#864).
    private var ltcBadgeText: String? {
        guard let channel = stripedTimecode?.ltcChannel ?? ltcExcludedChannel else { return nil }
        return LTCBadgeLabel.text(
            channel: channel,
            startTimecode: stripedTimecode?.anchorTimecode.displayString,
            isFiltered: ltcExcludedChannel != nil && item.playsOriginalSourceAudio == false
        )
    }

    private func ltcDetectedBadge(_ badgeText: String) -> some View {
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
