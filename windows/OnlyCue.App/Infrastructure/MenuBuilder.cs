using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Document;

namespace OnlyCue.App.Infrastructure;

/// <summary>
/// Builds the document window's menu bar — the Windows face of macOS
/// <c>AppCommands</c>. Item accelerators are display text only
/// (<c>KeyboardAcceleratorTextOverride</c>); the keys themselves go through
/// <see cref="ActionRouter"/>, so a rebinding in Settings → Keyboard takes
/// effect everywhere at once.
/// </summary>
public static class MenuBuilder
{
    private static readonly Dictionary<MenuBar, List<Action>> Refreshers = [];

    public static void Build(MenuBar bar, DocumentViewModel document, ActionRouter router, AppShell shell)
    {
        bar.Items.Clear();
        var refreshers = Refreshers[bar] = [];
        string Chord(KeymapAction action) => shell.Keymap.ChordFor(action).WindowsDisplayString;

        MenuFlyoutItem Item(string title, Action invoke, string? accelerator = null, string? id = null)
        {
            var item = new MenuFlyoutItem { Text = L.T(title) };
            if (accelerator is not null)
            {
                item.KeyboardAcceleratorTextOverride = accelerator;
            }

            item.Click += (_, _) => invoke();
            if (id is not null)
            {
                AutomationProperties.SetAutomationId(item, id);
            }

            return item;
        }

        MenuFlyoutItem ActionItem(string title, KeymapAction action, string? id = null) =>
            Item(title, () => _ = document.PerformAsync(action), Chord(action), id);

        ToggleMenuFlyoutItem Toggle(string title, Func<bool> get, Action<bool> set, string? accelerator = null, string? id = null)
        {
            var item = new ToggleMenuFlyoutItem { Text = L.T(title), IsChecked = get() };
            if (accelerator is not null)
            {
                item.KeyboardAcceleratorTextOverride = accelerator;
            }

            item.Click += (_, _) =>
            {
                set(item.IsChecked);
                // Re-read every toggle: re-clicking the checked mode unchecks it
                // locally while the model (and so the truth) is unchanged.
                foreach (var refresh in refreshers)
                {
                    refresh();
                }
            };
            refreshers.Add(() => item.IsChecked = get());
            if (id is not null)
            {
                AutomationProperties.SetAutomationId(item, id);
            }

            return item;
        }

        MenuBarItem Menu(string title, params MenuFlyoutItemBase[] items)
        {
            var menu = new MenuBarItem { Title = L.T(title) };
            AutomationProperties.SetAutomationId(menu, "menu" + title.Replace(" ", string.Empty));
            foreach (var item in items)
            {
                menu.Items.Add(item);
            }

            return menu;
        }

        MenuFlyoutSeparator Sep() => new();

        // File
        var recent = new MenuFlyoutSubItem { Text = L.T("Open Recent") };
        refreshers.Add(() =>
        {
            recent.Items.Clear();
            foreach (var path in shell.Recents.Paths)
            {
                recent.Items.Add(Item(Path.GetFileName(path), () => _ = shell.OpenPathAsync(path)));
            }

            recent.IsEnabled = recent.Items.Count > 0;
        });
        var import = ActionItem("Import Media…", KeymapAction.ImportMedia, "importMediaMenuItem");
        refreshers.Add(() => import.IsEnabled = !document.IsShowMode);
        bar.Items.Add(Menu("File",
            Item("New", shell.NewDocument, "Ctrl+N", "newMenuItem"),
            Item("New from Template…", () => _ = shell.NewFromTemplateAsync(), "Ctrl+Shift+N"),
            Item("Open…", () => _ = shell.OpenAsync(), "Ctrl+Shift+O", "openMenuItem"),
            recent,
            Sep(),
            Item("Save", () => _ = document.SaveAsync(), "Ctrl+S", "saveMenuItem"),
            Item("Save As…", () => _ = document.SaveAsAsync(), "Ctrl+Shift+S", "saveAsMenuItem"),
            Sep(),
            import,
            ActionItem("Export Cues…", KeymapAction.ExportCues, "exportCuesMenuItem"),
            Item("Export Bundle…", () => _ = ExportActions.ExportBundleAsync(document, shell.OpenDocuments), id: "exportBundleMenuItem"),
            Item("Export PotPlayer Bookmarks…", () => _ = ExportActions.ExportPotPlayerAsync(document, shell.OpenDocuments), id: "exportPotPlayerMenuItem"),
            Item("Send to grandMA2…", () => document.RequestSheet(SheetKind.SendToMa2), id: "sendToMA2MenuItem"),
            Item("Send Songs to grandMA2…", () => document.RequestSheet(SheetKind.BatchSendToMa2), id: "batchSendToMA2MenuItem"),
            Item("Export grandMA2 plugin…", () => document.RequestSheet(SheetKind.ExportMa2Plugin), id: "exportMA2PluginMenuItem"),
            Sep(),
            Item("Save Template As…", () => _ = TemplateActions.SaveTemplateAsync(document)),
            Item("Load Template…", () => _ = TemplateActions.LoadTemplateAsync(document)),
            Sep(),
            Item("Export Cue List…", () => _ = CueTransferActions.ExportAsync(document), id: "exportCueListMenuItem"),
            Item("Import Cue List…", () => _ = CueTransferActions.ImportAsync(document), id: "importCueListMenuItem"),
            Sep(),
            Item("Settings…", shell.ShowSettings, "Ctrl+,", "settingsMenuItem"),
            Sep(),
            Item("Close", () => router.CloseWindow(), "Ctrl+W"),
            Item("Exit", shell.Exit)));

        // Edit
        var undo = Item("Undo", () => document.UndoCommand.Execute(null), "Ctrl+Z", "undoMenuItem");
        var redo = Item("Redo", () => document.RedoCommand.Execute(null), "Ctrl+Y", "redoMenuItem");
        var delete = Item("Delete", () => document.DeleteSelectedCuesCommand.Execute(null), "Del", "deleteCuesMenuItem");
        refreshers.Add(() =>
        {
            undo.Text = document.UndoMenuTitle;
            undo.IsEnabled = document.Undo.CanUndo;
            redo.Text = document.RedoMenuTitle;
            redo.IsEnabled = document.Undo.CanRedo;
            delete.IsEnabled = document.IsCueMode;
        });
        bar.Items.Add(Menu("Edit",
            undo,
            redo,
            Sep(),
            Item("Select All Cues", () =>
            {
                document.CueList.SetSelection(document.CueList.Rows.Select(row => row.Id));
                document.Waveform.RefreshMarkers();
            }, "Ctrl+A"),
            delete));

        // View
        bar.Items.Add(Menu("View",
            ActionItem("Zoom In Horizontally", KeymapAction.WaveformZoomIn),
            ActionItem("Zoom Out Horizontally", KeymapAction.WaveformZoomOut),
            ActionItem("Actual Horizontal Size", KeymapAction.WaveformZoomReset),
            Sep(),
            Toggle("Cue Mode", () => document.IsCueMode, _ => document.EditorMode = EditorModeKind.Cue, "Ctrl+1", "cueModeMenuItem"),
            Toggle("Lyric Mode", () => document.IsLyricMode, _ => document.EditorMode = EditorModeKind.Lyric, "Ctrl+2", "lyricModeMenuItem"),
            Toggle("Show Mode", () => document.IsShowMode, _ => document.EditorMode = EditorModeKind.Show, "Ctrl+3", "showModeMenuItem"),
            Sep(),
            Toggle("Show Media Sidebar", () => document.IsSidebarVisible, value => document.IsSidebarVisible = value),
            Toggle("Show Inspector", () => document.IsInspectorVisible, value => document.IsInspectorVisible = value, "Ctrl+Alt+I"),
            Item("Mini Player", () => shell.ToggleMiniPlayer(router.Window), "Ctrl+Alt+M", "miniPlayerMenuItem"),
            Item("Show Main Window", shell.ShowMainWindow, null, "showMainWindowMenuItem"),
            Sep(),
            WorkspaceUi.BuildMenu(router.Window, refreshers),
            Sep(),
            Toggle("Show Notes Overlay", () => document.ShowNotesOverlay, value => document.ShowNotesOverlay = value, Chord(KeymapAction.ToggleNotesOverlay)),
            Toggle("Show Lyrics Overlay", () => document.ShowLyricsOverlay, value => document.ShowLyricsOverlay = value),
            Toggle("Show Timeline Breakdown", () => document.ShowTimelineBreakdown, value => document.ShowTimelineBreakdown = value, Chord(KeymapAction.ToggleTimelineBreakdown), "showTimelineBreakdownMenuItem"),
            Toggle("Show Tempo Grid", () => document.Waveform.ShowTempoGrid, value => document.Waveform.ShowTempoGrid = value, Chord(KeymapAction.ToggleTempoGrid)),
            Toggle("Follow Playhead", () => document.Waveform.FollowPlayhead, value => document.Waveform.FollowPlayhead = value),
            Toggle("Split Channels", () => document.Waveform.SplitChannels, value => document.Waveform.SplitChannels = value)));

        // Cue
        bar.Items.Add(Menu("Cue",
            ActionItem("Add Cue at Playhead", KeymapAction.AddCue, "addCueMenuItem"),
            ActionItem("Duplicate at Playhead", KeymapAction.DuplicateCueAtPlayhead),
            ActionItem("Nudge Back", KeymapAction.NudgeSelectedCueBack),
            ActionItem("Nudge Forward", KeymapAction.NudgeSelectedCueForward),
            Sep(),
            ActionItem("Snap to Playhead", KeymapAction.SnapSelectedCueToPlayhead),
            ActionItem("Snap to Nearest Beat", KeymapAction.SnapSelectedCuesToBeat),
            ActionItem("Snap to Nearest Bar", KeymapAction.SnapSelectedCuesToBar),
            Sep(),
            Item("Renumber…", () => document.RequestSheet(SheetKind.RenumberCues), id: "renumberMenuItem"),
            Item("Auto-Number Cues", () => document.AutoFillCueNumbersCommand.Execute(null), id: "autoFillMenuItem")));

        // Playback
        bar.Items.Add(Menu("Playback",
            ActionItem("Play / Pause", KeymapAction.PlayPause, "playPauseMenuItem"),
            ActionItem("Go to Previous Cue", KeymapAction.StepPrevCue),
            ActionItem("Go to Next Cue", KeymapAction.StepNextCue),
            Item("Previous Song", () => _ = document.StepSongAsync(forward: false)),
            Item("Next Song", () => _ = document.StepSongAsync(forward: true)),
            Sep(),
            ActionItem("Speed Up", KeymapAction.PlaybackRateUp, "playbackRateUpMenuItem"),
            ActionItem("Slow Down", KeymapAction.PlaybackRateDown, "playbackRateDownMenuItem"),
            ActionItem("Reset Speed", KeymapAction.PlaybackRateReset, "playbackRateResetMenuItem"),
            Sep(),
            Toggle("Play Once", () => document.Model.PlaybackMode == PlaybackMode.PlayOnce, _ => document.SetPlaybackMode(PlaybackMode.PlayOnce), id: "playbackModePlayOnceMenuItem"),
            Toggle("Loop Current Media", () => document.Model.PlaybackMode == PlaybackMode.Loop, _ => document.SetPlaybackMode(PlaybackMode.Loop), id: "playbackModeLoopMenuItem"),
            Toggle("Auto Play Next Media", () => document.Model.PlaybackMode == PlaybackMode.AutoNext, _ => document.SetPlaybackMode(PlaybackMode.AutoNext), id: "playbackModeAutoNextMenuItem"),
            Sep(),
            Toggle("Pause at Each Cue", () => document.PauseAtEachCue, value => document.PauseAtEachCue = value, Chord(KeymapAction.TogglePauseAtEachCue))));

        // Tools
        bar.Items.Add(Menu("Tools",
            Item("Manage Types…", () => document.RequestSheet(SheetKind.ManageTypes), id: "manageTypesMenuItem"),
            Sep(),
            Item("Edit Note Overlay Appearance…", () => document.RequestSheet(SheetKind.NotesOverlayAppearance)),
            Sep(),
            Item("OSC Monitor…", () => document.RequestSheet(SheetKind.OscMonitor), id: "oscMonitorMenuItem"),
            Item("MIDI Monitor…", () => document.RequestSheet(SheetKind.MidiMonitor), id: "midiMonitorMenuItem"),
            Item("Timecode Settings…", () => document.RequestSheet(SheetKind.TimecodeSettings), id: "timecodeSettingsMenuItem")));

        // Help
        bar.Items.Add(Menu("Help",
            Item("Keyboard Shortcuts", () => document.RequestSheet(SheetKind.ShortcutReference), "F1", "keyboardShortcutsMenuItem"),
            Item("Check for Updates…", () => _ = shell.CheckForUpdatesAsync(interactive: true), id: "checkForUpdatesMenuItem"),
            Item("About OnlyCue", () => _ = shell.ShowAboutAsync())));

        Refresh(bar, document);
    }

    public static void Refresh(MenuBar bar, DocumentViewModel document)
    {
        if (Refreshers.TryGetValue(bar, out var refreshers))
        {
            foreach (var refresh in refreshers)
            {
                refresh();
            }
        }
    }

    public static void Forget(MenuBar bar) => Refreshers.Remove(bar);
}
