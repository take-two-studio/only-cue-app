# Spec: Modular workspace (phase B)

**Status:** approved (interview 2026-12-25)
**Epic:** #872
**Area:** `area:ui`
**Builds on:** `2026-07-31-rearrangeable-workspace.md` (phase A, #714)
**Constrained by:** ADR-023 (editor modes), ADR-029 (dark only), #617 (1280 pt design width)

## Goal

Every region of the document window is a module. The designer decides where each
one sits, how big it is, which ones share an area as tabs, and which are hidden.
The interaction follows Adobe's panels.

## Decisions

| # | Decision | Why |
|---|---|---|
| 1 | Free splits plus tab groups | Fixed columns cannot give a full-width waveform. A grid has to be recomputed whenever the window changes size |
| 2 | Eight modules, listed below | Monitors, exporters and type management are opened rarely and stay as sheets |
| 3 | Each editor mode keeps its own arrangement, plus Apply Layout to All Modes | Placing cues and running a show need different things on screen. The command saves arranging three times |
| 4 | Modules can always be moved, with no lock | Matches Adobe. Reset to Saved Layout is the way back from a slip |
| 5 | A workspace remembers changes made while it is selected | Replaces phase A's snapshot rule. Losing an arrangement by switching away costs too much once arranging is free |
| 6 | One window for now, stored as a list of windows | Separate windows can be added later without converting saved workspaces |
| 7 | An arrangement may never need more than 1280 x 700 pt | Any saved workspace then opens on any Mac, so the app never has to choose what to hide |
| 8 | After updating, the window is arranged as before | Nobody who does not want this should have to find things again |

Carried over from phase A: arrangements live in `UserDefaults`, never in the
document. They do not enter the undo history and do not mark the document as
edited. Applying a workspace affects the frontmost window only.

## Modules

| Module | Contents | Minimum (pt) |
|---|---|---|
| Media | Item list | 240 x 140 |
| Video | Video surface | 240 x 150 |
| Waveform | Waveform or timeline breakdown, with the LTC ruler | 420 x 180 |
| Transport | Playback controls | 560 wide, fixed height |
| Clock | Media name, playhead clock, LTC and MTC status | 240 x 116 |
| Cue list | Cues for the active item | 300 x 180 |
| Lyrics | Lyric queue and placed lines | 260 x 180 |
| Notes | Notes of the current cue | 200 x 110 |

Heights include the module header.

- The waveform and LTC ruler stay together. They share zoom, scroll and the
  playhead line, which only line up at the same width.
- The transport cannot share an area as a tab, because it would then be possible
  to lose the controls behind another module.
- The editor mode decides what can be edited, wherever a module sits. Lyrics are
  editable in Lyric mode only. Everything is read-only in Show mode.
- Notes is new. The notes overlay on the video stays.
- Anything window-wide (shortcuts, menu commands, file drops) belongs to the
  window, never to a module, because a module may not be on screen.

### Media without video

An audio item has no picture, so the video module gives up its space while one is
active and takes it back when a video is selected. The arrangement itself does
not change. With no media at all, the video module shows the import prompt and
the waveform and transport give up their space. Overlays that normally sit on the
video move to the waveform when the video is not on screen.

## Layout model

A tree. A node is either a split (row or column, with a share for each child) or
a tab group (modules, plus which one is in front). Each module appears at most
once, so a tab group can be addressed by any module in it.

- Video and waveform take up the slack when the window changes size, and in a
  column so do the media, cue and lyrics lists. Everything else keeps the size it
  was given, as the sidebar and inspector always have. A child that would fall
  under its minimum gets the minimum and the rest is divided again. The transport
  takes its fixed height in a column that has something else in it.
- A hidden module keeps its place in the tree, so showing it again puts it back
  where it was.
- Empty groups disappear, a split with one child becomes that child, and a split
  inside a split of the same direction is merged into it.
- An operation that would need more than 1280 x 700 pt is refused and changes
  nothing.
- Drawing is flat: every visible module is a sibling with a computed frame.
  Moving a module changes its frame, not its place in the view tree, so the
  waveform does not decode again and the video does not reload.

### Saved phase-A workspaces

`workspaceLayout.v1` is read once and converted. Sidebar width becomes the media
module's width, inspector width becomes the right column's width, and collapsed
panes become hidden modules. The v1 data is left in place, so going back to an
older version still works.

## Window

- Modules are separated by a 6 pt gap. Dragging the gap resizes the two sides
  and stops at their minimums. VoiceOver can adjust them as well.
- Each module has a 28 pt header with its name, or one tab per module.
- The mode switcher moves to the title bar, since the video can be hidden.
- The window cannot be made smaller than its arrangement needs. When a new
  arrangement needs more room, the window grows.
- `NavigationSplitView` is no longer used. It was the source of #617.
- `⌃⌘S` shows or hides Media. `⌥⌘I` shows or hides the cue list, or the lyrics in
  Lyric mode.

## Rearranging

Dragging a header by more than 5 pt picks the module up.

| Pointer over | Result |
|---|---|
| Middle or header of a module | Joins it as a tab |
| Near an edge of a module | Splits that module in half |
| Within 14 pt of the window's edge | Takes a quarter of the window along that side |
| Any of these without enough room | "Not enough room", and releasing changes nothing |

View > Workspace > Modules lists all eight with checkmarks. Hiding is also
available from the module header. A module shown again goes back to where it was,
or joins the largest suitable area as a tab if there is no longer room. The last
visible module cannot be hidden.

## Workspaces

- Selecting a workspace shows its latest arrangement, including unsaved changes.
- **Reset to Saved Layout** restores the selected workspace only.
- **Save Changes to Workspace** makes the current arrangement the saved one.
- **Save Current Layout As…** creates a new workspace.
- Two built-ins, which cannot be renamed, deleted or saved over:
  - **Default**: the window as it was before this change.
  - **Full-Width Waveform**: media, video and cue list on top, the waveform across
    the whole window below. Its Show mode has a large clock, cue list and notes.
- Reset to Default from phase A becomes redundant and is removed.

## Out of scope

Separate windows for modules, temporarily maximizing a module, layout undo,
importing or exporting workspaces, and `.cuelist` changes.

## Testing

- The layout model is pure and unit tested, including long random sequences of
  drops that check no module is lost, duplicated or squeezed under its minimum.
- UI tests cover what needs a real window: gaps, tabs, the module menu, dragging a
  header, shortcuts with the cue list hidden, and the 1280 pt opening width.
