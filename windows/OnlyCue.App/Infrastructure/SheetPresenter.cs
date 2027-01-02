using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.App.Views;
using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.Infrastructure;

/// <summary>
/// Presents the document's modal sheets as <c>ContentDialog</c>s (parent spec:
/// sheets → ContentDialog on Windows). Each dialog is a thin view over a
/// view model from <c>OnlyCue.App.ViewModels.Sheets</c>; nothing here mutates
/// the model directly.
/// </summary>
public sealed partial class SheetPresenter(Window window, DocumentViewModel document, WinUiDialogService dialogs, AppShell shell)
{
    public async Task ShowAsync(SheetRequest request)
    {
        try
        {
            switch (request.Kind)
            {
                case SheetKind.ExportCues:
                    await ExportCuesAsync();
                    break;
                case SheetKind.ExportBundle:
                    await ExportActions.ExportBundleAsync(document, shell.OpenDocuments);
                    break;
                case SheetKind.ExportPotPlayer:
                    await ExportActions.ExportPotPlayerAsync(document, shell.OpenDocuments);
                    break;
                case SheetKind.SendToMa2:
                    await SendToMa2Async();
                    break;
                case SheetKind.BatchSendToMa2:
                    await BatchSendToMa2Async();
                    break;
                case SheetKind.ExportMa2Plugin:
                    await ExportMa2PluginAsync();
                    break;
                case SheetKind.ManageTypes:
                    await ManageTypesAsync();
                    break;
                case SheetKind.TimecodeSettings:
                    await TimecodeSettingsAsync();
                    break;
                case SheetKind.EditMedia when request.Argument is Guid itemId:
                    await EditMediaAsync(itemId);
                    break;
                case SheetKind.CueNotes when request.Argument is Guid cueId:
                    await CueNotesAsync(cueId);
                    break;
                case SheetKind.CueType when request.Argument is Guid cueId:
                    await CueTypeAsync(cueId);
                    break;
                case SheetKind.CueTempo when request.Argument is Guid cueId:
                    await CueTempoAsync(cueId);
                    break;
                case SheetKind.RenumberCues:
                    await RenumberAsync();
                    break;
                case SheetKind.NotesOverlayAppearance:
                    await NotesOverlayAsync();
                    break;
                case SheetKind.OscMonitor:
                    await OscMonitorAsync();
                    break;
                case SheetKind.MidiMonitor:
                    await MidiMonitorAsync();
                    break;
                case SheetKind.ShortcutReference:
                    await ShortcutReferenceAsync();
                    break;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            await dialogs.AlertAsync(L.T("Something went wrong"), exception.Message);
        }
    }

    // MARK: - Building blocks

    private ContentDialog Dialog(string title, UIElement content, string primary, string? secondary = null, string close = "Cancel", string? id = null)
    {
        var dialog = new ContentDialog
        {
            Title = L.T(title),
            Content = new ScrollViewer { Content = content, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = L.T(primary),
            CloseButtonText = L.T(close),
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = window.Content.XamlRoot
        };
        if (secondary is not null)
        {
            dialog.SecondaryButtonText = L.T(secondary);
        }

        if (id is not null)
        {
            AutomationProperties.SetAutomationId(dialog, id);
        }

        return dialog;
    }

    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 10, MinWidth = 420 };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    private static TextBlock Header(string text) => new()
    {
        Text = L.T(text).ToUpperInvariant(),
        Style = (Style)Application.Current.Resources["DSSectionHeader"],
        Margin = new Thickness(0, 6, 0, 0)
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["DSSmall"],
        TextWrapping = TextWrapping.Wrap
    };

    private static TextBox Field(string header, string text, string id, Action<string> changed)
    {
        var box = new TextBox { Header = L.T(header), Text = text };
        box.TextChanged += (_, _) => changed(box.Text);
        AutomationProperties.SetAutomationId(box, id);
        return box;
    }

    private static CheckBox Check(string text, bool value, Action<bool> changed, string? id = null)
    {
        var box = new CheckBox { Content = text, IsChecked = value };
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        if (id is not null)
        {
            AutomationProperties.SetAutomationId(box, id);
        }

        return box;
    }

    private static UIElement TypeFilter(IEnumerable<TypeToggleViewModel> types, string hint, string idPrefix)
    {
        var panel = Stack(Header("Filter by Type"), Note(L.T(hint)));
        foreach (var type in types)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Bind.Brush(type.ColorHex), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Check(type.Name, type.IsSelected, value => type.IsSelected = value, idPrefix + type.Id.ToString("D").ToUpperInvariant()));
            panel.Children.Add(row);
        }

        return panel;
    }

    private static TextBlock IssuesBlock() => new()
    {
        Foreground = (Brush)Application.Current.Resources["DSDanger"],
        TextWrapping = TextWrapping.Wrap
    };

    // MARK: - Export

    private async Task ExportCuesAsync()
    {
        var vm = new ExportCuesViewModel(document);
        var format = new ComboBox { Header = L.T("Format"), ItemsSource = vm.TargetNames, SelectedIndex = vm.SelectedTargetIndex, MinWidth = 240 };
        format.SelectionChanged += (_, _) => vm.SelectedTargetIndex = format.SelectedIndex;
        AutomationProperties.SetAutomationId(format, "exportFormatPicker");
        var dialog = Dialog("Export Cues", Stack(format, TypeFilter(vm.Types, "Leave all unchecked to export every cue.", "exportTypeRow.")), "Export…", id: "exportSheet");
        if (await dialogs.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            await vm.ExportAsync();
        }
    }

    // MARK: - grandMA2

    private MediaItem? Ma2Item() => Ma2TargetForm.ResolveItem(document.Model, document.Model.ActiveItemId);

    private UIElement Ma2TargetFields(Ma2TargetSheetViewModel vm) => Stack(
        AutoNumberNote(vm),
        Header("Target"),
        SequenceNameField(vm),
        Field("Sequence slot", vm.SequenceSlot, "ma2SequenceSlotField", value => vm.SequenceSlot = value),
        Field("Executor page", vm.ExecutorPage, "ma2ExecutorPageField", value => vm.ExecutorPage = value),
        Field("Executor number", vm.ExecutorNumber, "ma2ExecutorNumberField", value => vm.ExecutorNumber = value),
        TypeFilter(vm.Types, "Leave all unchecked to push every cue.", "ma2TypeRow."));

    private static TextBlock AutoNumberNote(Ma2TargetSheetViewModel vm)
    {
        var note = Note(vm.AutoNumberNote ?? string.Empty);
        note.Visibility = Bind.VisibleIfText(note.Text);
        AutomationProperties.SetAutomationId(note, "ma2AutoNumberNote");
        return note;
    }

    /// <summary>On leaving it, the field shows the name that will be sent (#908).</summary>
    private static TextBox SequenceNameField(Ma2TargetSheetViewModel vm)
    {
        var box = Field("Sequence name", vm.SequenceName, "ma2SequenceNameField", value => vm.SequenceName = value);
        box.LostFocus += (_, _) => vm.CleanSequenceName();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.SequenceName) && box.Text != vm.SequenceName)
            {
                box.Text = vm.SequenceName;
            }
        };
        return box;
    }

    private async Task SendToMa2Async()
    {
        if (Ma2Item() is not { } item)
        {
            await dialogs.AlertAsync(L.T("Send to grandMA2"), L.T("Select a media item to export its cues."));
            return;
        }

        var vm = new Ma2PushViewModel(document, item, shell.Ma2Services);
        var issues = IssuesBlock();
        var content = Stack(Note(vm.HeaderText), Ma2TargetFields(vm), issues);
        while (true)
        {
            var dialog = Dialog("Send to grandMA2", content, "Push…", id: "ma2PushSheet");
            dialog.IsPrimaryButtonEnabled = vm.Host.Length > 0;
            if (await dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
            {
                return;
            }

            if (vm.Prepare())
            {
                break;
            }

            issues.Text = string.Join("\n", vm.Issues);
            content.Children.Remove(issues);
            content.Children.Add(issues);
            ((ScrollViewer)dialog.Content).Content = null;
        }

        var confirm = Dialog("Send to grandMA2",
            Stack(Note(L.F("This replaces sequence %@ on the console.", vm.SequenceSlot)), Note(string.Join("\n", vm.ConfirmingCommands ?? []))),
            "Replace and Push", close: "Back", id: "ma2ConfirmSheet");
        if (await dialogs.ShowAsync(confirm) != ContentDialogResult.Primary)
        {
            return;
        }

        var progress = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)Application.Current.Resources["DSFontMono"] };
        AutomationProperties.SetAutomationId(progress, "ma2PushProgress");
        var running = Dialog("Send to grandMA2", Stack(progress), "Close", close: "Cancel", id: "ma2ProgressSheet");
        running.IsPrimaryButtonEnabled = false;
        vm.PropertyChanged += (_, _) => window.DispatcherQueue.TryEnqueue(() =>
        {
            progress.Text = string.Join("\n", vm.Steps.Select(step => $"{Glyph(step.State.Status)} {step.Title}{(step.State.Message is { } m ? " — " + m : string.Empty)}"))
                            + (vm.ResultText is { } result ? "\n\n" + result : string.Empty);
            running.IsPrimaryButtonEnabled = !vm.IsRunning;
        });
        var push = vm.PushAsync();
        var shown = dialogs.ShowAsync(running);
        if (await Task.WhenAny(push, shown) == shown && vm.IsRunning)
        {
            vm.Cancel();
        }

        await push;
    }

    private static string Glyph(Ma2StepStatus status) => status switch
    {
        Ma2StepStatus.Done => "✓",
        Ma2StepStatus.Failed => "✗",
        Ma2StepStatus.Running => "…",
        _ => "·"
    };

    private static TextBox BatchField(string text, string placeholder, string id, Action<string> changed)
    {
        var box = new TextBox { Text = text, PlaceholderText = placeholder };
        box.TextChanged += (_, _) => changed(box.Text);
        AutomationProperties.SetAutomationId(box, id);
        return box;
    }

    /// <summary>One line of the batch sheet: song, MA name, slot, executor.</summary>
    private static Grid BatchLine(params FrameworkElement[] cells)
    {
        GridLength[] widths = [new(1, GridUnitType.Star), new(1, GridUnitType.Star), new(70), new(80)];
        var line = new Grid { ColumnSpacing = 8 };
        for (var column = 0; column < cells.Length; column++)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[column] });
            Grid.SetColumn(cells[column], column);
            line.Children.Add(cells[column]);
        }

        return line;
    }

    private async Task BatchSendToMa2Async()
    {
        var vm = new Ma2BatchPushViewModel(document, shell.Ma2Services);
        var header = Note(vm.HeaderText);
        var warnings = new TextBlock { Foreground = (Brush)Application.Current.Resources["DSTextPrimary"], TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(warnings, "ma2BatchNameWarnings");
        void Refresh()
        {
            header.Text = vm.HeaderText;
            warnings.Text = string.Join("\n", vm.NameWarnings);
            warnings.Visibility = Bind.VisibleIfText(warnings.Text);
        }

        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(BatchLine(Note(L.T("Song")), Note(L.T("MA name")), Note(L.T("Slot")), Note(L.T("Executor"))));
        foreach (var row in vm.Model.Rows)
        {
            var id = row.ItemId.ToString("D").ToUpperInvariant();
            var check = Check(row.Name, row.IsSelected, value => { row.IsSelected = value; Refresh(); }, "ma2BatchRowToggle." + id);
            var name = BatchField(row.MaName, L.T("MA name"), "ma2BatchName." + id, value => { row.MaName = value; Refresh(); });
            name.LostFocus += (_, _) => name.Text = row.MaName;
            var slot = BatchField(row.SlotText, L.T("Slot"), "ma2BatchSlot." + id, value => { row.SlotText = value; name.Text = row.MaName; Refresh(); });
            var exec = BatchField(row.ExecutorText, "1.1", "ma2BatchExecutor." + id, value => row.ExecutorText = value);
            list.Children.Add(BatchLine(check, name, slot, exec));
        }

        Refresh();
        var issues = IssuesBlock();
        var dialog = Dialog("Send Songs to grandMA2", Stack(header, list, warnings, issues), "Push…", id: "ma2BatchSheet");
        dialog.PrimaryButtonClick += (_, args) =>
        {
            vm.Revalidate();
            if (!vm.Model.CanPush)
            {
                issues.Text = string.Join("\n", vm.Messages);
                args.Cancel = true;
            }
        };
        if (await dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
        {
            return;
        }

        var progress = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var running = Dialog("Send Songs to grandMA2", Stack(progress), "Close", close: "Cancel");
        running.IsPrimaryButtonEnabled = false;
        vm.PropertyChanged += (_, _) => window.DispatcherQueue.TryEnqueue(() =>
        {
            progress.Text = string.Join("\n", vm.Progress.Select(song => $"{Glyph(song.State.Status)} {song.Name}  {Ma2BatchPushModel.ProgressNote(song.State)}"))
                            + (vm.Summary is { } summary ? "\n\n" + summary : string.Empty);
            running.IsPrimaryButtonEnabled = !vm.IsRunning;
        });
        var push = vm.PushAsync();
        var shown = dialogs.ShowAsync(running);
        if (await Task.WhenAny(push, shown) == shown && vm.IsRunning)
        {
            vm.Cancel();
        }

        await push;
    }

    private async Task ExportMa2PluginAsync()
    {
        if (Ma2Item() is not { } item)
        {
            return;
        }

        var vm = new Ma2PluginExportViewModel(document, item);
        var issues = IssuesBlock();
        var dialog = Dialog("Export grandMA2 plugin…", Stack(Ma2TargetFields(vm), issues), "Export…", id: "ma2PluginSheet");
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            if (!await vm.ExportAsync(DateTimeOffset.Now))
            {
                issues.Text = string.Join("\n", vm.Issues);
                args.Cancel = vm.Issues.Count > 0;
            }

            deferral.Complete();
        };
        await dialogs.ShowAsync(dialog);
    }

    // MARK: - Document settings

    private async Task ManageTypesAsync()
    {
        var vm = new TypeManagementViewModel(document);
        var list = new StackPanel { Spacing = 6 };

        void Rebuild()
        {
            list.Children.Clear();
            foreach (var row in vm.Rows)
            {
                var line = new Grid { ColumnSpacing = 8 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var colour = new DropDownButton
                {
                    Content = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Bind.Brush(row.ColorHex) }
                };
                var flyout = new MenuFlyout();
                foreach (var (hex, swatchName) in TypeManagementViewModel.Palette)
                {
                    var pick = new MenuFlyoutItem { Text = L.T(swatchName), Icon = new FontIcon { Glyph = "", Foreground = Bind.Brush(hex) } };
                    pick.Click += (_, _) => { vm.SetColor(row.Id, hex); Rebuild(); };
                    flyout.Items.Add(pick);
                }

                colour.Flyout = flyout;
                var name = new TextBox { Text = row.Name };
                name.LostFocus += (_, _) => { if (name.Text != row.Name) { vm.Rename(row.Id, name.Text); } };
                AutomationProperties.SetAutomationId(name, "typeName-" + row.Id.ToString("D").ToUpperInvariant());
                var hotkey = new ComboBox { ItemsSource = new[] { "—" }.Concat(Enumerable.Range(0, 10).Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList(), SelectedIndex = row.Hotkey is { } h ? h + 1 : 0 };
                hotkey.SelectionChanged += (_, _) => vm.SetHotkey(row.Id, hotkey.SelectedIndex <= 0 ? null : hotkey.SelectedIndex - 1);
                var visible = new CheckBox { IsChecked = row.IsVisible, MinWidth = 0 };
                visible.Click += (_, _) => vm.SetVisible(row.Id, visible.IsChecked == true);
                ToolTipService.SetToolTip(visible, L.T("Visible"));
                var delete = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, IsEnabled = vm.Rows.Count > 1 };
                // Confirm in a flyout, not a ContentDialog: this sheet is itself a
                // ContentDialog and WinUI shows one at a time.
                delete.Click += (_, _) =>
                {
                    if (vm.DeletionPlan(row.Id) is not { } plan)
                    {
                        return;
                    }

                    if (plan.ReferencedCueCount == 0)
                    {
                        vm.Delete(row.Id);
                        Rebuild();
                        return;
                    }

                    var confirm = new Button { Content = L.T("Delete"), Style = (Style)Application.Current.Resources["DSPrimaryButton"] };
                    var flyout = new Flyout
                    {
                        Content = new StackPanel
                        {
                            Spacing = 8,
                            MaxWidth = 280,
                            Children =
                            {
                                new TextBlock { Text = L.F("Delete “%@”?", plan.TypeName), Style = (Style)Application.Current.Resources["DSHeading"] },
                                Note(L.F("%lld cues will become “%@”.", plan.ReferencedCueCount, plan.ReassignTargetName)),
                                confirm
                            }
                        }
                    };
                    confirm.Click += (_, _) =>
                    {
                        flyout.Hide();
                        vm.Delete(row.Id);
                        Rebuild();
                    };
                    flyout.ShowAt(delete);
                };
                Grid.SetColumn(name, 1);
                Grid.SetColumn(hotkey, 2);
                Grid.SetColumn(visible, 3);
                Grid.SetColumn(delete, 4);
                line.Children.Add(colour);
                line.Children.Add(name);
                line.Children.Add(hotkey);
                line.Children.Add(visible);
                line.Children.Add(delete);
                list.Children.Add(line);
            }
        }

        Rebuild();
        var add = new Button { Content = L.T("Add Type") };
        add.Click += (_, _) => { vm.AddType(); Rebuild(); };
        AutomationProperties.SetAutomationId(add, "addTypeButton");
        var dialog = Dialog("Manage Types", Stack(Note(L.T("Name, colour, number-key hotkey and visibility for each cue type.")), list, add), "Done", close: "Close", id: "typeManagementSheet");
        await dialogs.ShowAsync(dialog);
    }

    private async Task TimecodeSettingsAsync()
    {
        var vm = new TimecodeSettingsViewModel(document);
        var picker = new ComboBox
        {
            Header = L.T("Framerate"),
            ItemsSource = TimecodeSettingsViewModel.Framerates.Select(TimecodeSettingsViewModel.Label).ToList(),
            SelectedIndex = TimecodeSettingsViewModel.Framerates.ToList().IndexOf(vm.Framerate)
        };
        picker.SelectionChanged += (_, _) => vm.Framerate = TimecodeSettingsViewModel.Framerates[picker.SelectedIndex];
        AutomationProperties.SetAutomationId(picker, "framerateSelector");
        var dialog = Dialog("Timecode Settings", Stack(picker, Note(L.T("Each clip carries its own start timecode — set it in Edit Media."))), "Apply", id: "timecodeSettingsSheet");
        if (await dialogs.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            vm.Apply();
        }
    }

    private async Task EditMediaAsync(Guid itemId)
    {
        var vm = new EditMediaViewModel(document, itemId);
        var item = document.Model.Items.First(candidate => candidate.Id == itemId);
        var error = IssuesBlock();
        var identity = Note($"{vm.FileName} · {vm.KindText} · {vm.DurationText}");
        AutomationProperties.SetAutomationId(identity, "mediaEditIdentity");

        // Background work for this sheet stops when it closes.
        using var sheetLifetime = new CancellationTokenSource();
        var preview = new Controls.MediaPreviewStrip();
        _ = LoadPreviewAsync(preview, item, sheetLifetime.Token);

        // LTC (v0.26 #754, v0.32 #793): channel, status, Re-detect / Clear — for the
        // clip being edited, scanned on its own when it is not the active one.
        var timecode = document.Timecode;
        MediaItem Live() => document.Model.Items.FirstOrDefault(candidate => candidate.Id == itemId) ?? item;
        var probe = new LtcProbe(item.Id == document.Model.ActiveItemId ? timecode.Track : item.RememberedLtc, timecode.ChannelCount ?? 2);
        var status = Note(timecode.StatusFor(item, probe));
        AutomationProperties.SetAutomationId(status, "mediaEditLTCStatus");
        var picker = new ComboBox { Header = L.T("Channel"), MinWidth = 240 };
        AutomationProperties.SetAutomationId(picker, "mediaEditLTCChannelPicker");
        var options = new List<LtcChannelSelection>();
        var rebuilding = false;

        void Rebuild()
        {
            rebuilding = true;
            var live = Live();
            var selected = live.LtcChannelSelection;
            var channels = Math.Max(probe.ChannelCount, Math.Max(probe.Track?.LtcChannel ?? 0, selected.Kind == LtcChannelKind.Channel ? selected.Index : 0) + 1);
            options = [LtcChannelSelection.Auto, .. Enumerable.Range(0, channels).Select(LtcChannelSelection.Channel), LtcChannelSelection.Denied];
            picker.ItemsSource = options.Select(option => option.Kind switch
            {
                LtcChannelKind.Auto => timecode.AutoChannelLabel(probe),
                LtcChannelKind.None => L.T("No LTC"),
                _ => timecode.ChannelName(option.Index, channels)
            }).ToList();
            picker.SelectedIndex = Math.Max(0, options.IndexOf(selected));
            status.Text = timecode.StatusFor(live, probe);
            rebuilding = false;
        }

        async Task ReprobeAsync()
        {
            try
            {
                probe = await timecode.ProbeAsync(Live(), sheetLifetime.Token);
                Rebuild();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Unreadable audio has its own status; anything else leaves the line as it was.
            }
        }

        async Task ActAsync(Func<Task> action)
        {
            await action();
            await ReprobeAsync();
        }

        Rebuild();
        _ = ReprobeAsync();
        picker.SelectionChanged += async (_, _) =>
        {
            if (!rebuilding && picker.SelectedIndex >= 0 && options[picker.SelectedIndex] != Live().LtcChannelSelection)
            {
                await ActAsync(() => timecode.SelectChannelAsync(itemId, options[picker.SelectedIndex]));
            }
        };
        var redetect = new Button { Content = L.T("Re-detect") };
        redetect.Click += async (_, _) => await ActAsync(() => timecode.RedetectAsync(itemId));
        AutomationProperties.SetAutomationId(redetect, "mediaEditLTCRedetect");
        var clear = new Button { Content = L.T("Clear") };
        clear.Click += async (_, _) => await ActAsync(() => timecode.ClearAsync(itemId));
        AutomationProperties.SetAutomationId(clear, "mediaEditLTCClear");

        var content = Stack(
            preview,
            identity,
            Field("Alternate name", vm.AlternateName, "mediaEditAlternateName", value => vm.AlternateName = value),
            Field("Start timecode", vm.StartTimecodeText, "mediaEditStartTimecode", value => vm.StartTimecodeText = value),
            Header("LTC"),
            picker,
            status,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { redetect, clear } },
            Check(L.T("Mute LTC for this clip"), vm.LtcMuted, value => vm.LtcMuted = value, "mediaEditMuteToggle"),
            Check(L.T("Play original source audio (with timecode)"), vm.PlaysOriginalSourceAudio, value => vm.PlaysOriginalSourceAudio = value, "mediaEditSourceAudioToggle"),
            error);
        var dialog = Dialog("Edit Media", content, "Save", id: "mediaEditSheet");
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!vm.Save())
            {
                error.Text = vm.Error ?? string.Empty;
                args.Cancel = true;
            }
        };

        // Show mode locks the media list: the sheet closes and its draft is dropped (#940).
        void CloseInShowMode(object? sender, object e)
        {
            if (document.IsShowMode)
            {
                dialog.Hide();
            }
        }

        document.PropertyChanged += CloseInShowMode;
        dialog.Opened += CloseInShowMode; // it may have waited for another dialog
        try
        {
            await dialogs.ShowAsync(dialog);
        }
        finally
        {
            document.PropertyChanged -= CloseInShowMode;
        }

        sheetLifetime.Cancel();
    }

    private async Task LoadPreviewAsync(Controls.MediaPreviewStrip preview, MediaItem item, CancellationToken cancellationToken)
    {
        if (document.Services.PathResolver.Resolve(item, document.DocumentDirectory) is not { } path)
        {
            return;
        }

        try
        {
            if (item.Media.Kind == MediaKind.Video && await shell.PosterAsync(path) is { } png)
            {
                await preview.ShowPosterAsync(png);
                return;
            }

            var excluded = item.Id == document.Model.ActiveItemId ? document.Timecode.ExcludedChannel : null;
            var data = await document.Services.Waveforms.LoadAsync(path, excluded, null, cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                preview.ShowWaveform(data);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The preview is decorative; the sheet stays usable without it.
        }
    }

    private async Task CueNotesAsync(Guid cueId)
    {
        var vm = new CueNotesViewModel(document, cueId);
        var box = new TextBox { Text = vm.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 140 };
        box.TextChanged += (_, _) => vm.Notes = box.Text;
        AutomationProperties.SetAutomationId(box, "cueNotesEditor");
        if (await dialogs.ShowAsync(Dialog("Notes", Stack(box), "Save", id: "cueNotesSheet")) == ContentDialogResult.Primary)
        {
            vm.Save();
        }
    }

    private async Task CueTypeAsync(Guid cueId)
    {
        var vm = new CueTypeViewModel(document, cueId);
        var list = new RadioButtons();
        foreach (var type in vm.Types)
        {
            list.Items.Add(new RadioButton { Content = type.Name, Tag = type.Id, IsChecked = type.Id == vm.SelectedTypeId });
        }

        list.SelectionChanged += (_, _) => { if (list.SelectedItem is RadioButton { Tag: Guid id }) { vm.SelectedTypeId = id; } };
        if (await dialogs.ShowAsync(Dialog("Type", Stack(list), "Save", id: "cueTypeSheet")) == ContentDialogResult.Primary)
        {
            vm.Save();
        }
    }

    private async Task CueTempoAsync(Guid cueId)
    {
        var vm = new CueTempoViewModel(document, cueId) { Detector = shell.TempoDetectorFor(document, cueId) };
        var bpm = Field("BPM", vm.BpmText, "cueTempoBpm", value => vm.BpmText = value);
        var bar = Field("Beats per bar", vm.BeatsPerBarText, "cueTempoBeatsPerBar", value => vm.BeatsPerBarText = value);
        var status = Note(string.Empty);
        var detect = new Button { Content = L.T("Detect"), IsEnabled = vm.Detector is not null };
        detect.Click += async (_, _) =>
        {
            await vm.DetectAsync();
            bpm.Text = vm.BpmText;
            status.Text = vm.DetectionStatus ?? string.Empty;
        };
        if (await dialogs.ShowAsync(Dialog("Tempo", Stack(bpm, bar, detect, status), "Save", id: "cueTempoSheet")) == ContentDialogResult.Primary)
        {
            vm.Save();
        }
    }

    private async Task RenumberAsync()
    {
        var vm = new RenumberCuesViewModel(document);
        var error = IssuesBlock();
        var dialog = Dialog("Renumber Cues", Stack(
            Note(vm.Count > 0 ? L.F("%lld selected cues", vm.Count) : L.T("All cues")),
            Field("Start", vm.StartText, "renumberStart", value => vm.StartText = value),
            Field("Interval", vm.IntervalText, "renumberInterval", value => vm.IntervalText = value),
            error), "Renumber", id: "renumberSheet");
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!vm.Apply())
            {
                error.Text = vm.Error ?? string.Empty;
                args.Cancel = true;
            }
        };
        await dialogs.ShowAsync(dialog);
    }

    private async Task NotesOverlayAsync()
    {
        var store = new NotesOverlayPreferencesStore(shell.Settings);
        var prefs = store.Load();
        var size = new Slider { Header = L.T("Font size"), Minimum = NotesOverlayPreferences.FontScaleMinimum, Maximum = NotesOverlayPreferences.FontScaleMaximum, StepFrequency = 0.05, Value = prefs.FontScale };
        var prefix = Check(L.T("Show cue number before the note"), prefs.ShowCueIdPrefix, _ => { });
        var position = new ComboBox
        {
            Header = L.T("Position"),
            ItemsSource = Enum.GetNames<NotesOverlayPosition>().Select(L.T).ToList(),
            SelectedIndex = (int)prefs.Position
        };
        var dialog = Dialog("Notes Overlay Appearance", Stack(position, size, prefix), "Save", "Restore Defaults", id: "notesOverlaySheet");
        switch (await dialogs.ShowAsync(dialog))
        {
            case ContentDialogResult.Primary:
                store.Save(prefs with { FontScale = size.Value, ShowCueIdPrefix = prefix.IsChecked == true, Position = (NotesOverlayPosition)Math.Max(0, position.SelectedIndex) });
                break;
            case ContentDialogResult.Secondary:
                store.RestoreDefaults();
                break;
        }

        shell.NotesOverlayChanged();
    }

    /// <summary>The one-time welcome (macOS <c>FirstLaunchSheet</c>), gated by
    /// <c>didShowFirstLaunchNudge</c>.</summary>
    public async Task ShowFirstLaunchAsync()
    {
        const string Key = "didShowFirstLaunchNudge";
        if (shell.Settings.GetBool(Key) == true)
        {
            return;
        }

        shell.Settings.SetBool(Key, true);
        UIElement Row(string glyph, string title, string subtitle, string? keycap)
        {
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18, Foreground = (Brush)Application.Current.Resources["DSCueIndigo"] });
            var text = new StackPanel { Children = { new TextBlock { Text = L.T(title), Style = (Style)Application.Current.Resources["DSHeading"] }, Note(L.T(subtitle)) } };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            if (keycap is not null)
            {
                var cap = new Border
                {
                    Padding = new Thickness(8, 2, 8, 2),
                    CornerRadius = (CornerRadius)Application.Current.Resources["DSRadiusSm"],
                    BorderBrush = (Brush)Application.Current.Resources["DSBorderStrong"],
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = keycap, Style = (Style)Application.Current.Resources["DSMonoSmall"] }
                };
                Grid.SetColumn(cap, 2);
                grid.Children.Add(cap);
            }

            return grid;
        }

        var docs = new HyperlinkButton { Content = L.T("Read the docs on GitHub ↗"), NavigateUri = new Uri("https://github.com/chienchuanw/only-cue#documents"), Style = (Style)Application.Current.Resources["DSLinkButton"] };
        var content = Stack(
            new Microsoft.UI.Xaml.Controls.Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/BrandHero.png")), Height = 72, HorizontalAlignment = HorizontalAlignment.Center },
            Note(L.T("Plan and run lighting cues against your media.")),
            Row("\uE896", "Import your media", "Drop an audio or video file to begin.", shell.Keymap.ChordFor(OnlyCue.Core.AppModel.Keyboard.KeymapAction.ImportMedia).WindowsDisplayString),
            Row("\uE707", "Mark your cues", "Press at the playhead to drop a cue.", shell.Keymap.ChordFor(OnlyCue.Core.AppModel.Keyboard.KeymapAction.AddCue).WindowsDisplayString),
            Row("\uE95A", "Run the show", "Stream SMPTE LTC and fire OSC in sync.", null),
            docs);
        var dialog = Dialog("Welcome to OnlyCue", content, "Get Started", close: "Close", id: "firstLaunchSheet");
        await dialogs.ShowAsync(dialog);
    }

    // MARK: - Monitors and help

    private async Task OscMonitorAsync()
    {
        var log = shell.Osc?.Server.Monitor;
        var status = Note(shell.OscStatusText());
        var text = new TextBlock { FontFamily = (FontFamily)Application.Current.Resources["DSFontMono"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(text, "oscMonitorLog");
        void Update() => window.DispatcherQueue.TryEnqueue(() =>
        {
            text.Text = log is null || log.RecentMessages.Count == 0 ? L.T("No messages yet.") : string.Join("\n", log.RecentMessages);
            status.Text = shell.OscStatusText();
        });
        EventHandler handler = (_, _) => Update();
        if (log is not null)
        {
            log.Changed += handler;
        }

        Update();
        var dialog = Dialog("OSC Monitor", Stack(status, text), "Clear", close: "Close", id: "oscMonitorSheet");
        dialog.PrimaryButtonClick += (_, args) => { log?.Clear(); args.Cancel = true; };
        await dialogs.ShowAsync(dialog);
        if (log is not null)
        {
            log.Changed -= handler;
        }
    }

    private async Task MidiMonitorAsync()
    {
        var text = new TextBlock { FontFamily = (FontFamily)Application.Current.Resources["DSFontMono"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        void Update() => window.DispatcherQueue.TryEnqueue(() =>
        {
            var lines = shell.MidiMonitorLines();
            text.Text = lines.Count == 0 ? L.T("No MIDI received yet.") : string.Join("\n", lines);
        });
        shell.MidiActivity += Update;
        Update();
        await dialogs.ShowAsync(Dialog("MIDI Monitor", Stack(Note(shell.MidiStatusText()), text), "Done", close: "Close", id: "midiMonitorSheet"));
        shell.MidiActivity -= Update;
    }

    private async Task ShortcutReferenceAsync()
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = 0;
        foreach (var (title, chord) in shell.ShortcutRows())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["DSBody"] };
            var keys = new TextBlock { Text = chord, Style = (Style)Application.Current.Resources["DSMonoSmall"] };
            Grid.SetRow(label, row);
            Grid.SetRow(keys, row);
            Grid.SetColumn(keys, 1);
            grid.Children.Add(label);
            grid.Children.Add(keys);
            row++;
        }

        await dialogs.ShowAsync(Dialog("Keyboard Shortcuts", grid, "Done", close: "Close", id: "shortcutReferenceSheet"));
    }
}
