# OnlyCue for Windows

The Windows port of OnlyCue: a WinUI 3 app on .NET 10 that opens, edits and saves
the same `.cuelist` documents as the macOS app. It has its own version and releases
(ADR-038), currently **0.32.2**, with the feature set of macOS 0.32.0 (see "Parity with
macOS 0.32.0" in the spec). The modular window of macOS 0.33.0 is not ported yet. Design:
[`docs/superpowers/specs/2026-12-25-windows-app-design.md`](../docs/superpowers/specs/2026-12-25-windows-app-design.md)
(parent: [`2026-08-08-windows-port-design.md`](../docs/superpowers/specs/2026-08-08-windows-port-design.md)),
decisions ADR-033 to ADR-036 in [`docs/decisions.md`](../docs/decisions.md).

## Requirements

- Windows 10 1809 or later, x64.
- To build: the [.NET 10 SDK](https://dotnet.microsoft.com/download) only — no Visual Studio
  (`winget install Microsoft.DotNet.SDK.10`).

## Layout

| Project | TFM | What it holds |
|---|---|---|
| `OnlyCue.Core` | `net10.0` | All pure logic: document model + migrations, `CueCommands`, exports, MA2/OSC/MIDI planning, LTC/MTC, tempo, waveform bucketing, keymap, workspaces, presentation rules |
| `OnlyCue.Services` | `net10.0` | Cross-platform I/O: MA2 telnet + FTP, OSC UDP server, settings file, update check, export writers |
| `OnlyCue.App.ViewModels` | `net10.0` | View models and the platform ports the app implements; reads the macOS String Catalog |
| `OnlyCue.Platform.Windows` | `net10.0-windows` | NAudio / Media Foundation / WASAPI / winmm / `MediaPlayer` |
| `OnlyCue.App` | `net10.0-windows` | The WinUI 3 app (unpackaged, self-contained) |
| `*.Tests`, `OnlyCue.App.UITests` | | xUnit; UI tests drive the real app with FlaUI |

`OnlyCue.sln` contains only the `net10.0` projects, so the macOS `make verify` can
build and test it. `OnlyCue.Windows.slnx` contains everything.

## Build and run

```powershell
dotnet build windows/OnlyCue.Windows.slnx
dotnet run --project windows/OnlyCue.App           # Start page
dotnet run --project windows/OnlyCue.App -- "C:\Shows\Act I.cuelist"
```

`--uitest` starts with an in-memory settings store, no update check and no
first-launch prompt (what the UI tests use).

Only one copy runs at a time, so `dotnet run` hands over to an installed OnlyCue that is
open. `--uitest` stays separate; for a separate copy with normal settings, pass
`--instance=<any name>`. Both then write the same settings file.

## Test

```powershell
dotnet test windows/OnlyCue.Windows.slnx                      # everything headless
$env:ONLYCUE_UI_TESTS = "1"; dotnet test windows/OnlyCue.App.UITests   # takes over the screen (~2.5 min)
```

Before pushing, run both and record the pass for the pre-push hook (Git Bash, OnlyCue
closed, about three minutes):

```bash
make setup            # once per clone
make verify-windows
```

A change confined to `windows/` no longer needs the Mac's `make verify`; see
[`docs/verification.md`](../docs/verification.md#local-gate).

- Core/Services/ViewModels tests are ported from the Swift `OnlyCueTests` and the
  golden vectors in `golden/`; they also run on the Mac via `make verify`.
- Platform tests use the fixtures in `OnlyCue/Resources/UITestFixtures/`. Tests that
  need real audio or MIDI hardware skip themselves when no device is present.
- UI tests build the app and launch that `OnlyCue.exe`; set `ONLYCUE_EXE` to the full
  path of another copy to drive that one. They mirror the Gherkin scenarios of #870. Close
  any running OnlyCue and keep the screen unlocked.

## Package

```powershell
powershell -ExecutionPolicy Bypass -File windows/scripts/publish.ps1   # -> windows/dist/OnlyCue-0.32.2-win-x64.zip and OnlyCue-0.32.2-Setup.exe
```

The zip is a self-contained folder: unzip and run `OnlyCue.exe`, no install and no
runtime download. `OnlyCue-<version>-Setup.exe` installs the same files for the current
user and opens `.cuelist` files on a double-click; building it needs Inno Setup 7 (`winget install JRSoftware.InnoSetup.7`), and its
tests skip themselves without it. MSIX and code signing wait on a certificate (spec W7).

## Differences from macOS

- **Media references** (ADR-036): a file imported on Windows is stored as a path blob
  in `bookmarkData`. A Mac document's media is found next to the document (or in its
  `Media/` folder, or via the bundle path); otherwise use Relink.
- **Playback rate** of audio files is varispeed: pitch follows speed. Video keeps its
  pitch, except while its sound is filtered or sent to Track channels, because the audio
  engine then plays it.
- **LTC on the default output** without Track channels silences the media, so that nothing
  mixes onto the LTC channel. Settings → Audio says so.
- **Mini Player**: one for the app (macOS has one per document); it follows the active
  window. Show Main Window lives in the document menu, so while every document window
  is collapsed into the Mini Player, its close button or right-click restores them.
- **OSC** runs one server for the app that drives the frontmost window, rather than
  one per window (ADR-016's "one document responds", made deterministic).
- **Names sent to grandMA2** (#908): Windows sends only characters that the console accepts
  and shows, and the batch sheet has an editable MA name per song. macOS follows in #954.
- **Keyboard**: ⌘ → Ctrl, ⌥ → Alt. Open is Ctrl+Shift+O because Ctrl+O is
  Import Media, as ⌘O is on macOS. All bindings are editable in Settings → Keyboard.
- **Settings** live in `%APPDATA%\OnlyCue\settings.json`, with the macOS
  `UserDefaults` key names. Waveform peaks are cached in `%LOCALAPPDATA%\OnlyCue\peaks`.
- **Localization**: English and Traditional Chinese from the shared macOS String
  Catalog (ADR-035). "System" follows the Windows display language.
