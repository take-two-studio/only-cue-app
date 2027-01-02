# OnlyCue for Windows — the runnable app (M1e → M4)

**Epic:** #728 · **Issue:** #870 · **Parent spec:** `docs/superpowers/specs/2026-08-08-windows-port-design.md`
**Status:** approved for execution · **Date:** 2026-12-25

The parent spec settled the architecture (WinUI 3 + C#, re-implemented core locked
by golden vectors, dark-only, monorepo). M0 and M1a–M1d plus the M3 pure-logic
contracts have landed; every one of them was a Mac-only slice. This spec covers
everything that needed a real Windows machine: the view models, the WinUI shell,
media, hardware I/O, and polish — the point where the port becomes an app.

## Goal

A Windows build that a lighting designer can install and use for the same show
work as on macOS: open a `.cuelist` saved on a Mac, import media, place and edit
cues against a waveform or video, hand the timing to a console (exports, MA2
telnet push, OSC, MIDI), drive LTC and MTC, and save a document the Mac opens.

## Decisions

### W1 — Project layout: two solutions, so macOS `make verify` keeps working

`scripts/dev/verify.sh` runs `dotnet test windows/OnlyCue.sln` on the Mac. A WinUI
project cannot build there, so the solution splits:

| Project | TFM | In `OnlyCue.sln` (Mac + Windows) | In `OnlyCue.Windows.slnx` |
|---|---|---|---|
| `OnlyCue.Core` (+ `.Tests`) | `net10.0` | yes | yes |
| `OnlyCue.Services` (+ `.Tests`) | `net10.0` | yes | yes |
| `OnlyCue.App.ViewModels` (+ `.Tests`) | `net10.0` | yes | yes |
| `OnlyCue.Platform.Windows` (+ `.Tests`) | `net10.0-windows10.0.19041.0` | no | yes |
| `OnlyCue.App` (WinUI 3) | `net10.0-windows10.0.19041.0` | no | yes |
| `OnlyCue.App.UITests` (FlaUI) | `net10.0-windows` | no | yes |

- **`OnlyCue.Core`** — all pure, platform-free logic. D4's invariant
  ("vector-pinned ⇔ in Core") is widened, not dropped: Core holds logic pinned by
  a golden vector **or** by a ported Swift unit test. The Commands family,
  exporters, MA2 batch planning, MIDI mapping, keymap, workspace layout, update
  evaluation, tempo analysis and waveform bucketing all live here.
- **`OnlyCue.Services`** — cross-platform I/O: the MA2 telnet client, FTP upload,
  the OSC UDP listener, the GitHub update request, file-backed settings, document
  file I/O, media-path resolution. Tested over loopback sockets and temp folders.
- **`OnlyCue.App.ViewModels`** — `INotifyPropertyChanged` glue (CommunityToolkit.Mvvm)
  over Core and Services, plus the platform interfaces (`IPlayerEngine`,
  `IWaveformSource`, `ILtcOutput`, `IMtcOutput`, `IMidiInput`, dialogs). Tested with fakes.
- **`OnlyCue.Platform.Windows`** — NAudio over Media Foundation / WASAPI / winmm.
- **`OnlyCue.App`** — XAML only binds; code-behind does view plumbing (pointer
  input, drawing, focus), never document logic.

### W2 — Media engine: NAudio for audio, MediaPlayerElement for video

The open M2 question is closed as follows:

- **Audio files** play through NAudio: `MediaFoundationReader` → a sample
  provider chain → `WasapiOut`. Channel-level access is the deciding factor —
  music-only playback mutes the LTC channel of a striped file, and LTC detection
  reads individual channels. `MediaPlayer` exposes neither.
- **Video files** play through WinUI `MediaPlayerElement` (`Windows.Media.Playback`)
  with its own audio. Their waveform is decoded from the audio stream through the
  same Media Foundation reader. While LTC feeds Track channels, or a channel of the
  file is filtered out, the NAudio engine plays the sound next to a silent picture
  (#913). It is moved back when the two are more than 40 ms apart.
- **Normal playback and the LTC device** (#915): while LTC is routed to the default
  output, normal playback is muted, also between clips, so nothing mixes onto the LTC
  channel. Without Track channels the media is then silent, and Settings → Audio says
  so. The audio engine stays on the device a clip opened on: after the default output
  changes, playback is muted until the next clip if either device is the LTC device. If LTC stops by itself, playback is audible
  again.
- **Rate** (playback-rate badge) is varispeed in the audio engine: resampled, pitch
  follows. `MediaPlayer` keeps the pitch. AVPlayer's
  pitch-preserving rate has no in-box Windows equivalent; noted in-app as a known
  difference rather than pulled in as a native dependency.
- **Waveform drawing** uses Win2D (`CanvasControl`).

### W3 — Media references without security-scoped bookmarks

The schema has no path field, and adding one would mean a schema bump the Swift
side must lead. Instead the existing opaque `bookmarkData` carries a platform
blob, which is what it already is:

- A file imported **on Windows** stores `OCWP` ‖ `0x01` ‖ UTF-8 absolute path.
  macOS fails to resolve it as a bookmark and falls back to its relink flow
  (`MediaRelocator` → manual relink), which is the cross-machine path it already has.
- A file imported **on macOS** keeps its bookmark bytes untouched on Windows. The
  bookmark's cached POSIX path is read (the `book` format's path-component array,
  the same value `MediaRelocator.cachedPath` reads) only to recover the file
  name.
- Resolution order on Windows: `bundlePath` next to the document → the Windows
  path blob → the file name next to the document, then in its `Media/` folder →
  **relink** (a picker; on success the item's `bookmarkData` becomes a Windows blob).
- Resolved paths are a runtime cache and never rewrite a Mac bookmark on save
  unless the user relinks.

### W4 — Settings: JSON files in `%APPDATA%\OnlyCue`

Every macOS `UserDefaults` store (LTC routing, MTC output, MIDI map, keymap,
workspaces, templates, OSC server, MA2 connection, notes overlay, language,
recents, first-launch hints) is ported against one `ISettingsStore` abstraction
in Core. Services provides the file-backed implementation; tests use the
in-memory one. Keys keep their macOS names so a future settings import is a copy.

### W5 — Keyboard

macOS chords map `⌘` → `Ctrl`, `⌥` → `Alt`; `⇧` stays. Plain-key bindings
(Space, digits, `S`, arrows) are unchanged. The customizable keymap keeps the
macOS action identifiers so presets are portable.

While a dialog is open over a document window, every shortcut of that window is off,
playback keys included (#961). Return and Space belong to the dialog, and in Show mode
they would otherwise be GO and Play. Other document windows, the Mini Player, MIDI and
OSC still work, so a show can go on behind a dialog. A key that is held while the dialog
closes does nothing until it is pressed again: a repeated Escape would be Stop.

The menu bar has the focus only after a click or Tab. WinUI also puts it there in a new
window and after a menu command, where Return and Space would open a menu besides being
GO and Play (#992); the waveform or the timeline breakdown gets it instead.
They also get it when the pane that had it is hidden, except in a window in the background,
which would take the keyboard from the one in use. Escape in a menu leaves the menu bar,
even after Tab: staying there would bring the problem back.

### W6 — Localization

English and Traditional Chinese, as on macOS. Windows embeds the macOS String
Catalog (`OnlyCue/Resources/Localizable.xcstrings`) and resolves the English
source keys through it at runtime (ADR-035), so both platforms share one
translation set and the keep-English list in `CONTEXT.md`. Strings Windows adds
that macOS lacks fall back to English until they are added to the catalog.
Settings → General → Language switches and relaunches, as on macOS.

### W7 — Updates and packaging

- Update check = the macOS `UpdateChecker` (semantic version compare), but against
  the highest published `windows-v*` release instead of GitHub's Latest, which is
  always the Mac's (ADR-038). Drafts and prereleases are skipped, and no Windows
  release yet counts as up to date. "Download" opens the release page. No silent
  install.
- Packaging = `dotnet publish` self-contained `win-x64`, as a zip and as
  `OnlyCue-<version>-Setup.exe` (Inno Setup 7, #928), by
  `windows/scripts/publish.ps1`. The script fails if File Explorer does not
  show every item in the zip (#925).
- The installer is per user, so it needs no administrator password. A newer version
  installs over the old one. Setup and uninstall stop while OnlyCue is running, and
  uninstall keeps settings and documents. It registers `.cuelist` for the user, and uninstall
  removes that (#933). The zip registers nothing.
- One copy of the app runs per Windows session. A later launch, such as a double-clicked
  document, hands its paths to the running copy, which opens them and comes to the
  front. If the running copy does not answer in 5 seconds, or one of the two runs as
  administrator, a second copy starts.
- The app is unpackaged
  (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`), so it runs from
  the folder with no runtime install. MSIX + signing stays open: it needs a
  certificate the project does not have.

### W8 — Design system

`OnlyCue/UI/DesignSystem/DS*.swift` is ported to a XAML `ResourceDictionary`
(`DS.xaml`) with the same token names. The main window is dark-only (ADR-029);
the WinUI default theme is replaced, not restyled per control. Inter is embedded
when its font files are available; otherwise Segoe UI Variable, recorded as a gap.

## Feature scope

Everything in the README feature list, mapped to the Swift subsystem it comes from:

| Area | Swift source | Windows home |
|---|---|---|
| Documents: open / save / new / templates / encrypted envelope / migrations | `Document/`, `TemplateStore` | Core, Services, ViewModels |
| Cue planning: add / delete / rename / number / fade / type / notes / tempo / nudge / snap / duplicate / renumber / auto-fill / retime / multi-select | `Commands/` | Core.Commands |
| Cue types: management, hotkeys, visibility, export flag, deletion plan | `CueCommands+Types`, `TypeManagementSheet` | Core, ViewModels |
| Media: import (multi), reorder, colour tag, alternate name, start TC, relink, remove | `CueCommands+Items/Media`, `MediaImporter` | Core, Services |
| Playback: play / pause / seek / rate / loop / auto-next / pause-at-each-cue | `PlayerEngine`, `CueCommands+Playback` | Platform, ViewModels |
| Waveform: dual envelope, zoom to 64×, follow, click-to-seek, cue markers, tempo grid, split channels | `Media/Waveform*`, `UI/Waveform*` | Core.Media, App |
| Editor modes: Cue / Lyric / Show; Show GO-by-type; notes overlay; timeline breakdown | `UI/` | ViewModels, App |
| Lyrics: lines, timing, offset, lane drag | `CueCommands+Lyrics`, `Lyrics*` | Core, App |
| Tempo: cue-anchored BPM, derived beat grid, spectral-flux detection | `Tempo/` | Core.Tempo |
| LTC: generation to a chosen output + channel role, detection on import, music-only, per-media start TC | `LTC/` | Core.Ltc, Platform |
| MTC output | `MIDI/MTC*` | Core.Midi, Platform |
| MIDI learn → GO / Stop | `MIDI/` | Core.Midi, Platform |
| OSC receive server + monitor | `OSC/` | Core.Osc, Services |
| grandMA2: telnet push, batch push, console scan, plugin export, FTP | `MA2/` | Core.Ma2, Services |
| Exports: CSV / TSV / grandMA2 / grandMA3 / PotPlayer bookmarks / bundle / `.occues` | `Document/*Export*`, `Utilities/*Writer` | Core.Export |
| Workflow: keymap, workspaces, recents, start page, first launch, mini player, HUD notes | `App/`, `UI/Workspace`, `UI/MiniPlayer*` | Core, ViewModels, App |
| Settings: General / Audio / Keyboard / OSC / MIDI / grandMA2 | `UI/*SettingsView` | ViewModels, App |
| Update check, zh-Hant | `Update/`, String Catalog | Core, Services, App |

## Verification

- **TDD by porting.** Each Swift unit's XCTest file is ported to xUnit first and
  seen red, then the C# unit is written to green. The Swift tests are the
  behavioural spec; where they reach into AppKit or AVFoundation the ported test
  pins the platform-independent half and the platform half gets its own test in
  `OnlyCue.Platform.Windows.Tests` against the shipped audio/video fixtures.
- **Golden vectors** stay the cross-platform gate and are untouched by this work.
- **BDD** — the user-visible Gherkin scenarios from #870 are mirrored in
  `OnlyCue.App.UITests` (FlaUI over UI Automation, `AutomationId`s matching the
  macOS accessibility identifiers in `docs/ui-sections.md`). They launch the real
  app and run only when `ONLYCUE_UI_TESTS=1`, so `dotnet test` in CI and on the
  Mac stays headless.
- **CI** — `ci.yml` additionally builds `OnlyCue.Windows.slnx` and runs its
  non-UI tests on `windows-latest`.

## Out of scope / known differences

- MSIX packaging and code signing (no certificate).
- Pitch-preserving rate change (W2).
- ASIO output: WASAPI only, as WASAPI shared mode is sufficient for LTC at the
  rates OnlyCue emits.
- Figma "Windows Screens" completion — the shell follows the macOS frames with
  the parent spec's chrome-only difference.

## Risks

- **Fidelity drift between the two Commands implementations.** No golden vector
  covers mutations; the ported Swift tests are the guard. Any behaviour the
  Swift test does not pin can drift.
- **LTC timing on WASAPI shared mode** — buffer latency is reported to the
  schedule the same way `AudioOutputLatency` does on macOS, but has only been
  checked against loopback, not a console.
- **Win2D on Windows App SDK 2.x** is a newer pairing; fall back to XAML
  geometry if it misbehaves.

## Parity with macOS 0.32.0

Windows ships as **0.32.0** once it matches the macOS 0.32.0 release (build 50).
**Status (2026-12-25): all 22 rows done**, each with view-model tests and the
user-visible ones driven by UI tests (`windows/OnlyCue.App.UITests`:
`TimecodeParityTests`, `WorkspaceTests`, `MiniPlayerTests`). From then on Windows
has its own version number and releases (ADR-038).
The checklist below was built from every GitHub release note (v0.1.0 – v0.32.0)
against the first Windows build (0.1.0). Each row names the release that
introduced it; the Core logic for all of them is already ported and tested —
the gaps are in the view-model and WinUI layers.

| # | Feature | Since |
|---|---|---|
| P1 | Fade band per cue on the waveform, in the type colour | 0.32 |
| P2 | LTC output status pill beside the playhead clock | 0.32 |
| P3 | Per-clip LTC channel (Auto / channel N / None), measured valid extent on the waveform, readout blank outside it | 0.32 |
| P4 | Edit Media LTC section: Detected / Remembered / Not found, Re-detect, Clear; detected LTC remembered in the document | 0.26 |
| P5 | `LTC` tag on media rows; LTC start-timecode badge on the preview | 0.20, 0.26 |
| P6 | Music-only waveform (LTC channel excluded) and Split Channels without the LTC lane | 0.20, 0.22 |
| P7 | Source audio (Music only / Original) in the clip's context menu | 0.20 |
| P8 | LTC strip: per-clip timecode ruler that follows zoom, moving playhead, mute button | 0.10, 0.12, 0.13 |
| P9 | Resizable / collapsible sidebar and inspector, remembered per editor mode | 0.21 |
| P10 | View ▸ Workspace: Save Current Layout As…, Overwrite, Manage Workspaces…, Reset to Default | 0.21 |
| P11 | Mini Player progress bar with click/drag seek and cue markers | 0.26, 0.28 |
| P12 | Song navigation `\|◀ ◀◀ ▶ ▶▶ ▶\|` in the transport and the Mini Player | 0.25 |
| P13 | Playback keys work while the Mini Player is active; closing the main window collapses into the Mini Player; View ▸ Show Main Window | 0.25 |
| P14 | Timeline Breakdown: re-show a single hidden lane | 0.11 |
| P15 | Lyric lane: click to drop the cursor line, drag a chip to retime | 0.4 |
| P16 | Selecting a cue scrolls the waveform to reveal it | 0.6 |
| P17 | Show in Explorer for a clip (macOS Show in Finder) | 0.8 |
| P18 | Edit Media preview strip: waveform for audio, poster frame for video | 0.16+ |
| P19 | Next-cue countdown in beats when the active cue carries a tempo | 0.3 |
| P20 | First-launch welcome sheet; waveform zoom hint | 0.7 |
| P21 | Notes overlay honours its appearance preferences (position, scale, colour, cue-number prefix) | 0.4 |
| P22 | Version 0.32.0 in the app, the About box and the update check | — |
