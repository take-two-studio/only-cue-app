# Follow grandMA2 — setup and troubleshooting

With **Follow MA2** on, running a cue on grandMA2 makes OnlyCue jump to the same cue and play. If the cue belongs to another song, OnlyCue switches to that song first.

The console reports its cues as MIDI Show Control (MSC) over Ethernet. OnlyCue only listens; it sends nothing back.

## Setup

**On the console:** Setup → Console → MIDI Show Control.

| Setting | Value |
|---|---|
| MSC Out | Ethernet |
| Port | `6004` |
| Exec | `Exec.Page` |
| Command | All |
| Send to | All |

**In OnlyCue:**

1. Connect the Mac to the console's network, in the same subnet.
2. Open **Settings → grandMA2** and turn on receiving. The port must match the console's.
3. Send each song to the console with **Send to grandMA2**, with an executor filled in. OnlyCue finds the song by that executor, and the cue by its number. The executor is saved with the song only once the push succeeds, or when you export the plugin.
4. Click **Follow MA2** under the clock.

![OnlyCue playing the second song from its first cue, with Follow MA2 on under the clock](images/follow-ma2.png)

> A push replaces the sequence in the slot you choose. If the show is already programmed, push to an empty sequence slot, or work on a copy of the showfile.

Follow MA2 is off every time a document opens, so a console on the network cannot move anything until you turn it on. It works in Cue, Lyric and Show modes. One document follows at a time: turning it on in a second window turns it off in the first. It keeps working while the main window is collapsed to the Mini Player.

## What the console does to OnlyCue

| On the console | In OnlyCue |
|---|---|
| Go, Goto, GoBack, or a cue fired by timecode | Jumps to the cue and plays |
| Pause, Continue, Off | Nothing |
| A cue within half a second of the current timecode, while playing | Nothing |

The last row keeps playback smooth when OnlyCue's own timecode drives the console: every cue the console fires comes back as a Go, and following it would pull playback back a little each time. The same goes for a cue that playback passed less than half a second before you paused or moved away.

While paused, a Go on the cue under the playhead starts playback. You can also act while OnlyCue is still opening the other song: pausing keeps it paused at the cue, and moving the playhead changes where it starts.

## The button

| Look | Meaning |
|---|---|
| Dim, no outline | Receiving is off. Click to open Settings. |
| Outlined | Not following. Click to start. |
| Filled | Following. Click to stop. |
| Red | The port could not be opened, and following is off. Point at it for the reason; click to open Settings. Once it is fixed, turn Follow MA2 on again. |

## When nothing moves

Open **Tools → MSC Monitor…** and run a cue on the console. The monitor lists each message and what OnlyCue did with it.

| The monitor shows | What to do |
|---|---|
| Follow MA2 is off | Click **Follow MA2** under the clock. |
| Set MSC Out Exec to Exec.Page on the console | Change **Exec** in the console's MSC settings. |
| No song on this Executor | Send the song to the console again with this executor. The executor is saved only when the push succeeds. |
| Several songs on this Executor | Give each song its own executor, or select the right song first. |
| No such Cue in the song | Check the cue number. Cues without a number are never matched. |
| Ignored: close to the current timecode | Normal when it is the cue that is playing. If it is a cue of another song, the two songs' timecodes overlap: give each song its own start timecode. |

If the monitor stays empty:

- **Local Network permission.** On macOS 15 and later, allow OnlyCue in System Settings → Privacy & Security → Local Network.
- **Firewall.** Allow incoming connections for OnlyCue if macOS asks.
- **Second network adapter on an onPC computer.** If the console's own MSC monitor shows output, look for another adapter in the MA-Net subnet, often a virtual one. The broadcast may leave through that adapter. Raise its interface metric in Windows, or disable it.
- **Port.** The status in Settings → grandMA2 must say that OnlyCue is listening.

## Security

MSC has no password. While Follow MA2 is on, any device on the same network can make OnlyCue jump and play. Use a network that only show equipment is on.
