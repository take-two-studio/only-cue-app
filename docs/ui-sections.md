# UI sections (canonical names)

These are the stable names to use in specs, issues, PRs, design docs, and verification scripts when referring to a part of the UI. The Swift type implementing each section is in parentheses; the accessibility identifier (where one exists) is in `code` so UI tests can target it directly.

## Document Window

The top-level per-`.cuelist` window. The title bar holds the document name, the editor mode as subtitle, and the **Mode Switcher** (`EditorModeSwitcher`, ID `editorModeSwitcher`). Below it is the **Workspace** (`WorkspaceView`): modules placed by the current mode's **Arrangement** (`ModuleArrangement`), separated by draggable **Gaps** (`ModuleDivider`, IDs `moduleDivider-<path>`).

A **Module** (`ModuleKind`, ID `module-<kind>`) is a **Module Header** (`ModuleHeader`, ID `moduleHeader-<kind>`) above its content. Modules can share an area, which then has one **Module Tab** for each. Dragging a header or tab moves the module, and the **Drop Preview** (`ModuleDropPreview`) shows where it would land. There are eight:

- **Media** (`ItemListPane`, ID `itemListPane`) — The list of `MediaItem`s in the project, with drag-reorder, multi-file picker entry, the per-item TC editor row (`MediaTimecodeRow`), and drop targets for new media. Row view: `ItemRowView`. Right-click → "Edit Media…" opens the **Edit Media sheet** (`MediaEditSheet`): a hero preview strip (`MediaPreviewStrip`, ID `mediaEditPreviewStrip` — audio waveform or video poster frame via `VideoPosterGenerator`) above a read-only file-identity row (`mediaEditIdentity`), then the alternate-name, start-timecode, and per-clip LTC-mute fields. Show mode locks the list: the pencil is gone, the editing menu items are greyed out, reordering and drops do nothing, an open Edit Media closes and drops its unsaved fields (the LTC channel, Re-detect and Clear apply at once, so those changes stay), and clicking another song works only while nothing is playing and no next song is loading.
- **Video** (`VideoPane`) — the picture (`AVPlayerLayerView`, ID `videoPreview`). Takes no space while the active item is audio. With no media at all it shows the **Import Well** (`DocumentEmptyState`, ID `documentImportWell`).
- **Waveform** — the timeline with the LTC ruler under it.
  - **Timeline** (`TimelinePane`) — either the **Waveform View** (`WaveformContainer` / `WaveformView`, IDs `videoWaveform` / `audioWaveform`) with cue markers and the draggable **Playhead Overlay** (`PlayheadOverlay`), or the **Timeline Breakdown** (`TimelineBreakdownView`, ID `timelineBreakdownArea`) when `View → Show Timeline Breakdown` is on. The waveform is overlaid by **Cue Markers** (`CueMarkersOverlay`), the **Tempo Grid Overlay** (`TempoGridOverlay`) when enabled, and the **Waveform Zoom Magnifier** (`WaveformZoomMagnifier`) on hover. Seek surface and visual layer are split (`WaveformSeekSurface` + `WaveformPlayheadVisual`) so cue markers remain reachable to clicks.
  - **LTC Strip** (`LTCStrip`, ID `ltcStrip`) — per-clip timecode ruler. Visible only when LTC routing is enabled and a media item is loaded (per-media LTC, epic #231).
- **Transport** (`TransportControls`, ID `transportControls`) — single-line SMPTE readout (`current / total` rendered as HH:MM:SS:FF at the project framerate, ID `currentTimeReadout`), an optional `SMPTE …` readout (ID `smpteTimecode`) shown only when LTC output is enabled in Settings, and the `Next:` countdown to the upcoming cue (also SMPTE-shaped, with an optional beat-tempo countdown when the next cue carries a tempo). No visible Play/Pause or Add Cue buttons — both are wired through hidden commands; Space toggles playback and the `.addCue` shortcut adds a cue at the playhead.
- **Clock** (`PlayheadClockPane`) — the active item's name above the **Playhead Clock** (`PlayheadClockHeader`, ID `playheadClock`), which shows the current time as SMPTE timecode (HH:MM:SS:FF) at the project framerate, with the LTC and MTC status pills.
- **Cue List** (`CueListPane`, ID `cueListPane`) — filterable list of cues for the active item with a leading color stripe and columns `#`, Name, Fade, Info (in that order); rows are `CueRowView`. The Time column was removed in #661; Fade returned as an editable column between Name and Info in #804. Includes the optional **BPM Column** (cue-anchored tempo). When no cues exist, shows the **Cue List Empty State**.
  - **Cue Row Interaction** — a single click in the `#`, `Name`, or `Info` column puts the caret in that field, and editing never moves the playhead. The leading colour stripe is the row's handle: clicking it selects the cue and seeks to its time. Holding a selection modifier anywhere on the row selects instead of editing or seeking, and the two modifiers mean different things: `⌘`-click toggles that one row in or out, `⇧`-click selects the contiguous run from the anchor (the last row clicked without `⇧`) to the clicked row, replacing the selection. `⌘⇧` is a `⇧`-click — adding a range to an existing selection is not supported. Show mode locks the three columns but keeps the stripe live.
  - **Cue Row Context Menu** — right-click on a row to edit Type, Notes, or Tempo, or to delete. On a selected row, Type and Delete act on the whole selection. Right-clicking a row whose field is open for editing gets AppKit's Cut/Copy/Paste field-editor menu instead — commit or `Esc` first to reach the cue menu. Notes and Tempo each launch a modal sheet (`CueNotesSheet`, `CueTempoSheet`) rather than a persistent inspector pane. Inline editing on the row itself covers Number, Name, and Fade. The standalone `CueInspectorView` was removed in favor of this row-and-modal model.
- **Lyrics** (`LyricsInspectorPane`, ID `lyricsInspectorPane`) — paste, the queue of unplaced lines, the placed lines and the offset. Editable in Lyric mode only.
- **Notes** (`NotesPane`, ID `notesPane`) — the notes of the cue at the playhead in large type.

A module the editor mode has made read-only ends in the **Read-only Footer** (`ReadOnlyFooter`, ID `readOnlyFooter`).

A **Workspace Preset** (`WorkspaceLayout`) is a named set of arrangements, one per editor mode, chosen from View → Workspace. **Default** and **Full-Width Waveform** are built in. A preset remembers changes made while it is in use until Reset to Saved Layout, and Save Changes to Workspace makes them the saved version. **Manage Workspaces** (`ManageWorkspacesSheet`, ID `manageWorkspacesSheet`) renames and deletes presets.

**Preview Overlays** (`PreviewOverlays`) sit on the video, or on the waveform while no video is on screen: the **Notes Overlay** (`NotesOverlayView`) when `⇧⌘N` is on, the **Lyrics Overlay** (`LyricsOverlayView`), and the **LTC Badge** (ID `ltcDetectedBadge`).

## Auxiliary surfaces

Sheets, panels, and overlays that float over (or replace) the Document Window:

- **First Launch Sheet** (`FirstLaunchSheet`) — one-time welcome.
- **Export Cues Sheet** (`ExportSheet`, via `ExportSheetPresenter`) — `File → Export Cues…` (`⇧⌘E`).
- **Timecode Settings Sheet** (`TimecodeSettingsSheet`) — project-wide framerate and start TC.
- **Type Management Sheet** (`TypeManagementSheet`) — `CuePointType` editor.
- **Notes Overlay Appearance Sheet** (`NotesOverlayPreferencesSheet`) — overlay position / font / color.
- **OSC Monitor Sheet** (`OSCMonitorView`) — `Tools → OSC Monitor…`.
- **MSC Monitor Window** (`MSCMonitorView`, via `MSCMonitorWindow`) — `Tools → MSC Monitor…`; app-wide, needs no document.
- **Document Shortcut Hints** (`DocumentShortcutHints`) — on-screen cheat-sheet.

## Settings tabs

The app's Settings window (`⌘,`) hosts these tabs as siblings:

- **Audio** (`AudioSettingsView`) — master LTC enable toggle and per-channel role routing.
- **OSC** (`OSCSettingsView`) — receive-only OSC server enable + listen port.
- **grandMA2** (`MA2SettingsView`) — console address for Send to grandMA2, and the MSC receiver's switch, port and status.
- **Keyboard** (`KeyboardSettingsView`) — rebind any command, per-row reset, Reset All.

When adding a new UI surface, give it a canonical name here in the same PR — specs and verification scripts reference these names rather than file paths.
