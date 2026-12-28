using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Settings;
using OnlyCue.Core.AppModel;
using OnlyCue.Core.AppModel.Keyboard;
using Windows.System;

namespace OnlyCue.App.Views;

/// <summary>The Settings window (macOS ⌘, → Ctrl+,): General, Audio,
/// Keyboard, OSC, MIDI and grandMA2, as siblings in one window.</summary>
public sealed class SettingsWindow : Window
{
    private readonly AppShell _shell;
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private KeyboardSettingsViewModel? _keyboard;

    public SettingsWindow(AppShell shell)
    {
        _shell = shell;
        Title = L.T("Settings") + " — OnlyCue";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnlyCue.ico"));
        WindowSizing.ResizeDips(this, 860, 640);

        var nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Top,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            Content = new ScrollViewer { Content = _page, Padding = new Thickness(24) }
        };
        foreach (var (tag, title, glyph) in new[]
                 {
                     ("general", "General", ""), ("audio", "Audio", ""), ("keyboard", "Keyboard", ""),
                     ("osc", "OSC", ""), ("midi", "MIDI", ""), ("ma2", "grandMA2", "")
                 })
        {
            var item = new NavigationViewItem { Content = L.T(title), Tag = tag, Icon = new FontIcon { Glyph = glyph } };
            AutomationProperties.SetAutomationId(item, "settingsTab-" + tag);
            nav.MenuItems.Add(item);
        }

        nav.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is NavigationViewItem { Tag: string tag })
            {
                Show(tag);
            }
        };
        nav.SelectedItem = nav.MenuItems[0];
        Content = new Grid { Background = (Brush)Application.Current.Resources["DSSurface"], Children = { nav } };
        ((Grid)Content).KeyDown += OnKeyDown;
        WindowChrome.ApplyDark(this);
        AutomationProperties.SetAutomationId(nav, "settingsWindow");
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static TextBlock Header(string text) => new() { Text = L.T(text).ToUpperInvariant(), Style = Style("DSSectionHeader"), Margin = new Thickness(0, 12, 0, 4) };

    private static TextBlock Note(string text) => new() { Text = text, Style = Style("DSSmall"), TextWrapping = TextWrapping.Wrap };

    private static StackPanel Page(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 10, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    public void Show(string tag)
    {
        _keyboard = null;
        _page.Content = tag switch
        {
            "audio" => _shell.BuildAudioSettings(),
            "keyboard" => KeyboardPage(),
            "osc" => OscPage(),
            "midi" => _shell.BuildMidiSettings(),
            "ma2" => Ma2Page(),
            _ => GeneralPage()
        };
    }

    private UIElement GeneralPage()
    {
        var vm = new GeneralSettingsViewModel(_shell.Settings);
        var language = new ComboBox
        {
            Header = L.T("Language"),
            ItemsSource = vm.Languages.Select(GeneralSettingsViewModel.LanguageName).ToList(),
            SelectedIndex = vm.Languages.ToList().IndexOf(vm.SelectedLanguage),
            MinWidth = 220
        };
        AutomationProperties.SetAutomationId(language, "languagePicker");
        var restart = new Button { Content = L.T("Relaunch"), Style = Style("DSPrimaryButton"), Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(restart, "relaunchButton");
        restart.Click += (_, _) => _shell.Relaunch();
        language.SelectionChanged += (_, _) =>
        {
            vm.SelectedLanguage = vm.Languages[language.SelectedIndex];
            restart.Visibility = vm.NeedsRestart ? Visibility.Visible : Visibility.Collapsed;
        };
        var updates = new Button { Content = L.T("Check for Updates…") };
        updates.Click += (_, _) => _ = _shell.CheckForUpdatesAsync(interactive: true);
        return Page(Header("General"), language, Note(vm.RestartNote), restart, Header("Updates"), updates,
            Note(L.F("OnlyCue %@", Core.AppModel.Update.AppVersion.CurrentString)));
    }

    private UIElement KeyboardPage()
    {
        var vm = _keyboard = new KeyboardSettingsViewModel(_shell.Keymap);
        var list = new StackPanel { Spacing = 2 };
        var conflicts = Note(vm.ConflictText);

        void Rebuild()
        {
            list.Children.Clear();
            foreach (var row in vm.Rows)
            {
                var line = new Grid { ColumnSpacing = 12 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.Children.Add(new TextBlock { Text = row.Title, Style = Style("DSBody"), VerticalAlignment = VerticalAlignment.Center });
                var chord = new Button
                {
                    Content = row.ChordText,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Foreground = row.HasConflict ? (Brush)Application.Current.Resources["DSDanger"] : (Brush)Application.Current.Resources["DSTextPrimary"]
                };
                var action = row.Action;
                chord.Click += (_, _) => { vm.BeginRecording(action); Rebuild(); chord.Focus(FocusState.Programmatic); };
                AutomationProperties.SetAutomationId(chord, "keymapChord-" + action.RawValue());
                var reset = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, IsEnabled = row.IsCustom };
                reset.Click += (_, _) => { vm.Reset(action); Rebuild(); };
                ToolTipService.SetToolTip(reset, L.T("Reset to Default"));
                Grid.SetColumn(chord, 1);
                Grid.SetColumn(reset, 2);
                line.Children.Add(chord);
                line.Children.Add(reset);
                list.Children.Add(line);
            }

            conflicts.Text = vm.ConflictText;
        }

        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(KeyboardSettingsViewModel.RecordingAction) && !vm.IsRecording)
            {
                Rebuild();
            }
        };
        Rebuild();
        var resetAll = new Button { Content = L.T("Reset All…") };
        resetAll.Click += async (_, _) =>
        {
            var dialog = new ContentDialog
            {
                Title = L.T("Reset All…"),
                Content = L.T("Restore every shortcut to its default?"),
                PrimaryButtonText = L.T("Reset All"),
                CloseButtonText = L.T("Cancel"),
                XamlRoot = Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                vm.ResetAll();
                Rebuild();
            }
        };
        return Page(Header("Keyboard"), Note(vm.Instructions), list, conflicts, resetAll);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_keyboard is not { IsRecording: true } vm)
        {
            return;
        }

        if (e.Key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        e.Handled = true;
        if (e.Key == VirtualKey.Escape)
        {
            vm.CancelRecording();
            return;
        }

        if (KeyChord.FromWindowsKey((int)e.Key, ActionRouter.CurrentModifiers()) is { } chord)
        {
            vm.Record(chord);
        }
    }

    private UIElement OscPage()
    {
        var vm = new OscSettingsViewModel(_shell.OscSettings, _shell.Osc?.Server);
        var enabled = new ToggleSwitch { Header = L.T("Enable OSC server"), IsOn = vm.Enabled };
        enabled.Toggled += (_, _) => vm.Enabled = enabled.IsOn;
        AutomationProperties.SetAutomationId(enabled, "oscServerToggle");
        var port = new TextBox { Header = L.T("Listen port"), Text = vm.PortText, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var error = Note(string.Empty);
        var status = Note(vm.StatusText);
        port.LostFocus += (_, _) =>
        {
            vm.PortText = port.Text;
            vm.CommitPort();
            error.Text = vm.PortError ?? string.Empty;
            status.Text = vm.StatusText;
        };
        vm.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(() => status.Text = vm.StatusText);
        var addresses = new StackPanel { Spacing = 2 };
        foreach (var entry in vm.Addresses)
        {
            addresses.Children.Add(new TextBlock { Text = entry.DisplayPattern, Style = Style("DSMonoSmall"), IsTextSelectionEnabled = true });
        }

        return Page(Header("OSC"), enabled, port, error, status, Header("Supported address patterns"), addresses,
            Note(L.T("Send these from Bitfocus Companion, a StreamDeck or grandMA3 to drive the transport.")));
    }

    private UIElement Ma2Page()
    {
        var vm = new Ma2SettingsViewModel(_shell.Ma2Connection, _shell.ScanForConsolesAsync, _shell.LocalAddresses);
        var host = new TextBox { Header = L.T("Console IP / hostname"), Text = vm.Host, Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
        var port = new TextBox { Header = L.T("Telnet port"), Text = vm.PortText, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(host, "ma2HostField");
        var note = Note(string.Empty);
        void Commit()
        {
            vm.Host = host.Text;
            vm.PortText = port.Text;
            vm.Commit();
            note.Text = vm.Note ?? string.Empty;
        }

        host.LostFocus += (_, _) => Commit();
        port.LostFocus += (_, _) => Commit();
        var scan = new Button { Content = L.T("Scan Network") };
        var ring = new ProgressRing { IsActive = false, Width = 18, Height = 18 };
        scan.Click += async (_, _) =>
        {
            ring.IsActive = true;
            scan.IsEnabled = false;
            await vm.ScanAsync();
            host.Text = vm.Host;
            note.Text = vm.Note ?? string.Empty;
            ring.IsActive = false;
            scan.IsEnabled = true;
        };
        var scanRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { scan, ring } };
        return Page(Header("grandMA2"), host, port, scanRow, note,
            Note(L.T("OnlyCue logs in with grandMA2's default administrator account.")));
    }
}
