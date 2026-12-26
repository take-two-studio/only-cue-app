# Follow grandMA2 (MSC in) — design

**Date:** 2026-12-26
**Issues:** #896, #897, #898, #899 (Windows)
**Status:** Approved (2026-12-26)

## Goal

When a cue is executed on grandMA2, OnlyCue jumps to the matching cue and plays
from there. The console sends MIDI Show Control (MSC) over Ethernet; OnlyCue
listens, finds the song by executor and the cue by number, then seeks and plays.

This is the reverse of "Send to grandMA2" (#683) and depends on it: the executor
stored by a push is what identifies the song.

## Decisions

| Topic | Decision |
| --- | --- |
| On Go | Seek to the matching cue **and play**, like the existing GO. LTC / MTC continue from there. |
| Song match | By executor, against each clip's saved `ma2PushTarget`. Switches song automatically. |
| No match | Ignore. |
| Several songs on one executor | Use the active song if it is one of them; otherwise ignore and say why in the monitor. |
| While playing | Still jump, but ignore cues near the current position (the echo guard). |
| Echo window | 0.5 s. The provisional value was 1 s; measured delay is under 0.1 s. |
| Echo guard across songs | Compare timecode, not only position in the active song. See below. |
| Switches | Settings: enable receiving + port (default 6004). Main window: a **Follow MA2** button, off each time a document opens. Works in Cue, Lyric and Show modes. |
| Follow off | Traffic is still received and shown in the monitor; nothing moves. |
| Several windows | One document follows at a time. Turning it on in one window turns it off in the others. |
| Commands | `Go` and `Timed_Go` (its fade time is ignored). Everything else is ignored. |
| Transport | MSC over Ethernet (UDP). MIDI cable is a later addition. |
| Platforms | macOS first, with parsing and decisions pinned in `golden/`. Windows is a separate issue. |
| Schema | No `.cuelist` change. |

## Field-test findings (2026-12-26, onPC 3.9.60.50)

Console settings: MSC Out mode `Ethernet`, port `6004`, Exec `Exec.Page`,
command `All`, send to `All`.

| Console action | MSC received |
| --- | --- |
| Go | `01` Go, destination cue |
| Goto 12.5 | `01` Go, cue `12.500` |
| GoBack | `01` Go, destination cue. **Cannot be told apart from Go** |
| Pause | `02` Stop, cue `0.000` |
| Continue after a pause | `03` Resume |
| Off | `0A` with cue `0.000` |
| Go on an executor that is off | `01` Go; an extra `06` Set was also seen |
| Go on an executor that is not selected | `01` Go |
| Cue fired by timecode | `01` Go, 58–69 ms after its TrigTime, including generator start-up |
| Timecode starts between two cues | Nothing until the next cue is reached |

- Tested by telnet command, by timecode, and by pressing the executor's buttons
  in onPC with OnlyCue receiving (#897).
- Command to packet took 15–38 ms.
- Packets are broadcast from `<console>:6004` to the subnet broadcast address
  (`2.255.255.255:6004`).
- The executor arrives as **`exec.page`**, reversed from OnlyCue's `page.exec`:
  executor 108.1 arrives as `1.108`.
- The length field was correct in every packet, although the manual's examples
  are off by one.

`Go`, cue 12.500, executor 108.1:

```
47 4d 41 00 4d 53 43 00  1f 00 00 00  f0 7f 7f 02 7f 01  31 32 2e 35 30 30  00  31 2e 31 30 38  f7
"GMA\0MSC\0"             length (LE)  MSC header, Go     "12.500"           NUL "1.108"         end
```

### `NWListener` cannot be used

The OSC server's `NWListener` setup was tested against the console's broadcast.
It received the **first** datagram and none of the next four. Two BSD sockets
with `SO_REUSEADDR` + `SO_REUSEPORT` each received all five. A second
`NWListener` process on the same port failed with `EADDRINUSE`.

The receiver therefore uses a BSD socket read through a `DispatchSource`.

## Behaviour

### Decision order

A pure function takes the message and a snapshot of the document and player, and
returns `seekAndPlay(item, time)` or `ignore(reason)`.

1. Command is not `Go` / `Timed_Go` → ignore.
2. No executor in the message → ignore: "Set MSC Out Exec to Exec.Page on the console".
3. Find clips whose executor matches page and number.
   None → ignore. Several → the active clip if included, otherwise ignore as ambiguous.
4. Find the cue by number, compared in integer thousandths
   (`MA2CueNumber.components`). Cues without a number never match. None → ignore.
   The Show-mode cue-type filter does not apply: the console named an exact cue.
5. Playing, and inside the echo window → ignore.
6. Otherwise → seek and play, switching song first if needed.

When paused, step 5 is skipped: a Go on the cue under the playhead starts playback.

### Echo guard

When the console chases OnlyCue's timecode, every cue it fires is sent back as a
Go. Without a guard, each one would pull the playhead back by the round-trip delay.

A Go is an echo when the cue's timecode is within 0.5 s (inclusive) of the
current timecode, where timecode is the clip's start timecode plus position.

- For the active song this equals the distance from the playhead.
- **For another song it prevents a wrong switch.** Start timecode defaults to 0
  for every song, so overlap is common. Overlapping songs all fire on the
  console, because pushed sequences follow the selected timecode slot. Comparing
  only within the active song would let the other song's echo change songs
  mid-playback.
- While a song load or seek is in progress, the pending target is used as the
  current position.

- The console answers after the cue, so playback may have paused (Pause at Each
  Cue) or moved away by then. For 0.5 s, the position it left counts as well.
- While the window is loading another song, the player's position does not count:
  it still belongs to the song before.

Cost: a deliberate Go to a cue within 0.5 s of the current timecode, or of the
position playback left in the last 0.5 s, does nothing.

Limit: the comparison does not wrap at 24 hours, but LTC output does. After a
song crosses midnight, another song's echo can still switch to it.

### Seek and song switch

- Same song: cancel any pending seek, seek, then play, in one task (as `performGo`).
- Other song: set the active item through `CueCommands`, load it, seek, then play.
  Playback must not start at the old or default position first.
- A newer Go replaces one still in progress.
- Pausing before the landing keeps it paused at the cue. Play pressed before the
  landing does not start the old song. A seek before the landing replaces it.
  After such a seek or Play, turning Follow MA2 off does not undo the jump.
- Cues that the old position still passes before the landing do not trigger Pause
  at Each Cue.
- MTC sends nothing until the active song is the one loaded.
- A missing media file shows the existing relink alert.

## Architecture

| Part | File (under `OnlyCue/`) | Notes |
| --- | --- | --- |
| Message + parser | `MA2/MSCMessage.swift`, `MA2/MSCParser.swift` | Pure |
| Decision | `MA2/MA2FollowDecision.swift` | Pure |
| Receiver | `MA2/MSCReceiver.swift` | BSD socket; one per app, shared by all windows |
| Follow owner | `MA2/MA2FollowCoordinator.swift` | Which document follows; not saved |
| Host | `UI/MA2FollowHost.swift` | Runs the decision, drives the player |
| Settings | `UI/MA2SettingsView.swift` | Enable + port, in the existing grandMA2 pane |
| Button | `UI/MA2FollowPill.swift` | Under the clock in `PlayheadClockHeader`; beside the LTC / MTC pills it would cover the digits at the usual width |
| Monitor | `UI/MSCMonitorView.swift` | Tools menu; last 50 messages with the action or ignore reason |

An app-level receiver differs from the per-document OSC server (ADR-016) because
broadcast reaches every socket: per-document receivers would all act. This gets
its own ADR when implemented.

### Parser rules

- Require the `GMA\0MSC\0` header, then `F0 7F <device> 02 <format> <command> … F7`.
- Do not reject on a wrong length field; use the `F0 … F7` frame.
- Accept every device ID and command format in v1.
- `Timed_Go` has five time bytes before the cue.
- Accept `Exec.Page` as one field (`1.108`) and `Exec Page` as two (`1`, `108`).
- Cue: ASCII digits with at most three decimals.
- Malformed data returns nil and never crashes.

### Button states

| State | Meaning |
| --- | --- |
| Off | Not following |
| On | Following |
| Unavailable | Receiving is disabled in Settings; clicking opens Settings |
| Error | The port could not be opened; the reason is shown. Following has stopped |

## Setup and troubleshooting documentation

A user guide covers the console settings above, plus:

- **Nothing arrives, but the console's MSC monitor shows output.** On onPC, look
  for a second network adapter in the MA-Net subnet. On the test PC a virtual
  loopback adapter (2.0.0.1) had priority over the real one (2.0.0.193), so the
  broadcast never left the PC. Raising the virtual adapter's interface metric fixed it.
- **Song not found.** The clip needs an executor, set in Send to grandMA2.
- **Firewall.** macOS may ask to allow incoming connections.

## Testing

- **Golden** `golden/ma2-msc-v1.json`: captured packets (Go, decimal cue, Stop,
  `0A`, Set), hand-built ones (`Timed_Go`, two-field executor, no executor, wrong
  length, truncated, bad cue text), and decision cases including both sides of the
  0.5 s boundary, duplicate executors and overlapping songs.
- **Unit:** receiver over loopback, including several datagrams from one sender
  (the case `NWListener` failed); follow ownership between two documents; a newer
  Go replacing one in progress.
- **UI:** button default, toggle, and behaviour in all three modes.
- **On the rig:** the open checks below.

```gherkin
Scenario: Go on the console moves OnlyCue
  Given Follow MA2 is on and the song is on executor 108.1
  When the console executes cue 12.5 on executor 108.1
  Then OnlyCue seeks to cue 12.5 and plays

Scenario: Go for another song
  Given song A is active and song B is on executor 104.1
  When the console executes cue 1 on executor 104.1
  Then OnlyCue switches to song B and plays from cue 1

Scenario: The console echoes a timecode cue
  Given OnlyCue is playing and driving the console with LTC
  When playback passes a cue and the console reports it
  Then playback continues without a jump

Scenario: Follow is off
  Given a document was just opened
  When the console executes a cue
  Then nothing moves and the monitor lists the message
```

## Not yet verified

- OnlyCue's own LTC driving the console, which settles the 0.5 s window. The test
  used the console's internal generator.
- A continuous timecode jump. It was simulated by stopping and restarting the generator.
- A real console, and a session with several consoles.

## Out of scope

MSC over a MIDI cable, Pause / Resume / Off, OnlyCue sending MSC, device-ID
filtering, a Lua plugin transport, and the Windows app (follow-up issue).

## Delivery

1. Parser, decision and golden vectors.
2. Receiver, settings and monitor. Nothing moves yet; verify on the rig.
3. Follow button, seek and song switch, UI tests, user guide, ADR and architecture docs.
4. Windows: separate issue.
