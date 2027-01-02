# Verification

How we know the MVP works. Two layers: an end-to-end manual script (the source of truth) and a small automated suite that prevents regressions in the parts that are cheap to test.

## Manual end-to-end script

Run on a clean user account with a freshly installed DMG. Use bundled fixtures `sample.mp3` and `clip.mp4`.

1. Launch the app → a new untitled document opens with empty preview and empty cue list.
2. Drag `sample.mp3` onto the window → waveform appears, transport becomes active, time readout shows `00:03:04.000` (= duration).
3. Press space → audio plays, playhead line moves across the waveform with a floating HH:MM:SS label, time readout advances.
4. Drag the playhead line on the audio waveform → playback pauses, the line follows the cursor; release → playback resumes from the new position. Drag again while paused → playback stays paused after release.
5. Press `M` three times at different points → 3 cues appear in the list and as markers on the waveform.
6. Single-click cue #2's name → the caret lands in the field → rename to `Chorus` → press enter → list updates and the playhead has not moved.
7. Drag cue #2's waveform marker → its time field updates live; release → list reflects the new time.
8. Click cue #1's colour stripe in the list → playhead jumps to its time; pressing space resumes from there.
9. `⌘Z` → last edit undone. `⌘⇧Z` → redone. Repeat across mixed edits (rename + retime + delete).
10. `⌘S` → save as `Show.cuelist` to Desktop. Quit the app.
11. Re-launch → File → Open Recent → `Show.cuelist` → media reloads via bookmark, all cues intact, time fields match.
12. Repeat steps 2–11 with `clip.mp4` to validate the video path (preview pane shows picture stacked above a waveform strip; cue markers drag and seek on the strip; playhead line and scrub work on the strip just like on audio).
13. Move `sample.mp3` to a new folder, then reopen `Show.cuelist` → app surfaces a "Relink media…" alert; relinking restores playback.
14. Multi-import: drag `sample.mp3` and `clip.mp4` together onto the sidebar → both appear as items in drop order; the first one becomes active and loads in the preview. Add a cue to item 1, click item 2, add a different cue → switching back shows item 1's cues unchanged. Drag item 2 above item 1 in the sidebar, save and reopen → order persists. Press ⌫ on the active item → it is removed and selection advances; `⌘Z` restores both the item and the prior active selection.
15. Waveform zoom: with a ≥ 60 s media item active, pinch outward on the waveform → bars grow, a horizontal scroll bar appears, cue markers and the playhead remain time-aligned. Press `⌘0` → returns to fit-width. Press `⌘=` three times, then space → playhead moves to ~80% of the viewport then auto-scrolls forward so the playhead lands at ~20%. Click a cue's colour stripe in the cue list → seek snaps the playhead back into view. Switch to a different sidebar item → zoom resets to 1×. Confirm the playhead line is visibly thinner than before (1pt vs 2pt).

If any step fails, the MVP is not done.

## LTC output (manual — requires a multichannel audio interface)

The `ProgramAudioTap`, the `AVAudioEngine` on a device, and `AVPlayer` muting can't be exercised headlessly; verify by running the app against a real interface. The pure pieces (`ProgramAudioRingBuffer`, `LTCAudioOutput.makeBuffer`, `LTCRoutingSettings`) are unit-tested.

1. Fresh `UserDefaults` (or `LTCRoutingStore.shared.resetToDefault()`): `Settings → Audio` shows only the "Enable LTC output" toggle, off; the channel table and warnings are hidden; media plays with audio normally on the default output.
2. Toggle "Enable LTC output" on → the device picker, channel table, and "No channel is assigned to LTC" warning appear.
3. Pick the interface; assign channel 1 = LTC, channel 2 = Track L, channel 3 = Track R → the warning clears; no "no Track channels" hint.
4. Load a media file and press space → (a) clean LTC on channel 1 (verify with an LTC reader or a second app), (b) program audio audible on channels 2/3, (c) **no** program-audio bleed onto channel 1, (d) the Mac's normal output is silent for this media (`AVPlayer` muted).
5. Seek during playback → LTC re-cues to the new timecode; program audio follows within a fraction of a second.
6. Let the song play to its end → the music on channels 2/3 is heard to its last moment, and LTC stops with it (#965, #967).
7. Unplug the interface mid-playback → LTC stops, and the song goes on without it. Plug it in again → LTC and program audio resume at the song's current position. Change its sample rate in Audio MIDI Setup during playback → LTC and program audio go on at the song's position, at the right speed (#970, #983).
8. Set channels 2/3 back to Silent, with the interface as the Mac's default output → the song is silent and channel 1 carries only LTC, also when playback starts; the "Track L / Track R" hint appears in the Audio pane (#915).
9. During playback, make another device the default output → the song is heard there, and LTC stays on the interface. Make the interface the default again → the song is silent.
10. Set the output device to System Default and change the default output during playback → LTC moves to the new device at the right timecode.
11. Toggle "Enable LTC output" off → media audio returns to the normal output; no LTC is emitted.

## Automated suite

Cheap, fast tests that catch the regressions that humans miss.

### Unit (XCTest)

- `ProjectModelTests` — v2 JSON round-trip preserves all fields, sorted-key output is stable.
- `ProjectModelMigrationTests` — v1-with-media migrates to one item; v1-without-media migrates to empty items; unknown future versions throw.
- `CueTests` — color-hex validation, time bounds vs media duration.
- `CueCommandsTests` — cue add/delete/rename/retime register inverse undo against the active item; mutations no-op when no item is active.
- `CueCommandsItemTests` — addItem/addItems/removeItem/renameItem/reorderItems undo+redo; setActiveItem is not undoable; cue mutations are scoped to the active item.
- `MediaImporterTests` — single-file and batch imports append in order; partial failures yield `MediaImportError.batch`; first import sets active.
- `WaveformGeneratorTests` — peak array length matches requested resolution; deterministic for the same input.
- `BookmarksTests` — round-trip create → encode → decode → resolve on a temp file.
- `WaveformZoomControllerTests` — anchored zoom keeps the time under the gesture in place; clamping at 1× and 16×; reset restores fit-width + follow; auto-follow returns the leading-fraction target only when zoomed in, following, and past the trailing threshold.
- `LTCRoutingSettingsTests` — `isEnabled` defaults false; `isComplete` ⇔ enabled ∧ an LTC channel; transforms carry `isEnabled`; legacy JSON (no `isEnabled` key) decodes to false; round-trip.
- `ProgramAudioRingBufferTests` — push/drain ordering, wrap-around, underrun zero-fill, overflow drops oldest, push larger than capacity keeps newest, flush, odd/empty push are no-ops.
- `LTCAudioOutputTests` — `makeBuffer(channels:format:)` places each source on its channel with silence elsewhere, clamps out-of-range, nil on mismatched/empty; `renderFormat` non-standard channel counts; `buffersToSchedule` gap-fill.

### UI tests (XCUITest)

`OnlyCueUITests/` drives the real app: it launches it with a seeded document, clicks and types, and
checks what the window shows. A full run holds the screen for about ten minutes.

**When to add one.** Only for behavior a unit test cannot reach: keyboard focus, menus and context
menus, windows and sheets, drags, and what a mode hides or disables. Rules and calculations belong in
`OnlyCueTests`. Before adding a launch, see whether a suite that already opens the same seed can check
it too, in its own `XCTContext.runActivity`. Checks that change the document go last, or launch their own app.

Subclass `OnlyCueUITestCase` and start with `launchApp(seed:)`, which resets the settings and quits
any copy left running.

**How to wait.** XCTest's own waits look for the first time only after a full second. SwiftLint refuses
them here; use `Support/Waiting.swift`, which looks at once and then every 0.05 s (#909):

| To check that | Use |
|---|---|
| something shows up | `element.appears(within: 5)` |
| something goes away | `element.disappears(within: 5)` |
| a value or count is reached | `waitUntil(within: 5) { … }` |
| a size or a picture is final | `element.settledFrame()`, `window.settledScreenshot()` |
| it is safe to type | `app.focusedField.appears(within: 3)`, or `focusedWindow` for a shortcut |
| something does **not** happen | `element.staysAbsent(for: 1)` or `holds(for: 1) { … }` |

The last row matters most. Right after a click, a wrong result may not be on screen yet, so a bare
`XCTAssertFalse(element.exists)` passes whether the app is right or not. Wait first for something in the
same part of the window, or it may only mean that nothing has been drawn yet. Break the app once on
purpose to see such a check fail.

If a test is unstable, wait for the state it needs rather than adding a `Thread.sleep`.

#### Which suites run where

| Command | Selection |
|---|---|
| `make verify-ui` | the whole target, minus `scripts/dev/ui-baseline-suites.txt` |
| `make ui-baseline` | only the suites in that file |
| `scripts/dev/verify-ui.sh --only <Suite[/test]>...` | just those, while working on them |

The first two read the same list, so a suite cannot fall between them (#812).
`scripts/ci/check-ui-test-coverage.sh`, part of `make verify`, catches names left behind by a rename
and any `*ScreenshotTests` suite missing from the list (#909).

Only a full `make verify-ui` records a pass. Every run ends with its total time and ten slowest tests.

A suite belongs in the list only if it is a screenshot generator. Its pictures are for people to
compare, and nothing fails when they show the wrong window, so a check worth gating on needs a
behavioral test of its own. A behavioral suite that is merely
flaky does not qualify: parking it there means the regression it guards goes unverified, which is how
the Mini Player key-window bug (#770) survived three releases. Promote or park a suite on
measurement, never on the assumption that a fix worked (#819).

### Local gate

Tests run on the developer's machine, and a pre-push hook checks that they passed (#865). Enable it
once per clone with `make setup`. Records are split by platform (#870), so each change is tested
where it can be:

| Pushed change | `make verify` (Mac) | `make verify-ui` (Mac) | `make verify-windows` (Windows) |
|---|---|---|---|
| `docs/` and `*.md` only (also under `windows/`) | not needed | not needed | not needed |
| Unit tests, tooling, `golden/` | required | not needed | not needed |
| `OnlyCue/`, `OnlyCueUITests/`, `project.yml`, the UI-test scripts | required | required | not needed |
| Shared C# (`windows/OnlyCue.sln`: Core, Services, App.ViewModels and their tests) | either one | not needed | either one |
| The rest of `windows/` (WinUI app, platform layer, UI tests, scripts) | not needed | not needed | required |
| Anything, to `main` | required | required | when `windows/` differs from `origin/main` |

A Mac developer mirroring a Swift contract into the shared C# needs no Windows machine, and a
Windows developer changing only the WinUI app needs no Mac. A Mac change to shared C# is not built
against the WinUI app locally; the Windows job on the PR builds the whole solution and catches it.

- Commit first. A pass is recorded against the committed content, so a run on a dirty tree does not
  count. Rewording a commit or editing docs keeps the record.
- `make verify-windows` (Git Bash) runs `OnlyCue.Windows.slnx`, then the FlaUI UI tests against the
  app it just built, and records `core` and `windows`. Close OnlyCue first; it takes over the screen
  for about three minutes.
- `make verify-ui` drives the real desktop. It needs an unlocked screen, with OnlyCue closed, and
  takes over the mouse and keyboard until it finishes. The first run on a Mac asks for a password to
  enable UI automation. Hide windows that float above other apps, such as a drop-down terminal: the
  script waits up to a minute for that, then warns and goes ahead. It backs up OnlyCue's preferences and restores them afterwards.
- Both clean up after themselves (#869): seeded files, test preferences and, after a pass, this
  clone's DerivedData, so the next run builds from scratch. A failed run keeps DerivedData because the
  result bundle is in it, and `make ui-baseline` keeps it for the screenshots. After either UI run,
  `make verify` keeps it too, until `make verify-ui` passes or you run `make clean-tests`. Nothing
  removes it while Xcode is open or OnlyCue is running from it. After running tests from Xcode, use
  `make clean-tests`.
- `git push --no-verify` skips the hook, and merging on GitHub never runs it. Nothing tests `dev`
  after a merge, so two PRs that only break together surface at the release gate.

GitHub Actions runs one job on Windows for non-draft PRs that touch `windows/`, `golden/` or
`ci.yml`: the C# golden vectors (`OnlyCue.sln`), then the whole Windows solution
(`OnlyCue.Windows.slnx` — the WinUI app builds and its headless tests run).

### Windows app (#870)

The WinUI app cannot build on a Mac, so its own checks run on a Windows machine
([`windows/README.md`](../windows/README.md#test)):

| Layer | Command | Runs where |
|---|---|---|
| Core, Services, view models (ported Swift tests + golden vectors) | `dotnet test windows/OnlyCue.sln` | Mac (`make verify`) and Windows |
| Platform (Media Foundation, WASAPI, winmm) | `dotnet test windows/OnlyCue.Platform.Windows.Tests` | Windows; device tests skip without hardware |
| UI acceptance (FlaUI over the real app) | `ONLYCUE_UI_TESTS=1 dotnet test windows/OnlyCue.App.UITests` | Windows, unlocked screen, OnlyCue closed |

`make verify-windows` runs all three and records the pass for the pre-push hook (see the table
above).

## Performance budgets

Not formal perf tests, but anything outside these budgets is a bug to investigate, not ship around.

| Action | Budget |
|---|---|
| Open `.cuelist` (10 KB JSON, media on local SSD) | < 250 ms to interactive |
| Waveform render for 5-min audio | < 1 s after load (cache miss); instant (cache hit) |
| Add cue at playhead | < 16 ms (one frame) |
| Save document | < 50 ms |

## Distribution sanity check

Before tagging a release:

- `codesign --verify --deep --strict --verbose=2 OnlyCue.app` clean. (Passes for both ad-hoc and Developer ID signatures.)
- `spctl --assess --type execute OnlyCue.app` outcome depends on `RELEASE_MODE`:
  - **Unsigned (free-tier)**: returns "rejected: Unnotarized Developer ID" or similar — expected. End users use right-click → Open as documented in the install instructions.
  - **Signed**: must accept. If it rejects after stapling, re-staple and try again.
- DMG opens, drag-to-Applications works.
- First launch on a Mac that has never seen the app:
  - **Unsigned**: shows the standard "developer cannot be verified" Gatekeeper prompt; right-click → Open clears it; the app launches and the system remembers the override. Must **not** show "OnlyCue is damaged and can't be opened" — that indicates the ad-hoc signature didn't take.
  - **Signed**: launches silently with no Gatekeeper prompt.
