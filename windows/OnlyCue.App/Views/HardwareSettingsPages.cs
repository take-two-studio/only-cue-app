using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Settings;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Midi.Ports;

namespace OnlyCue.App.Views;

/// <summary>Settings → Audio (<c>AudioSettingsView</c>): the master LTC switch,
/// the output device, a role per output channel, and the LTC level.</summary>
public sealed partial class AudioSettingsPage : UserControl
{
    private readonly AppShell _shell;
    private readonly IAudioOutputDeviceCatalog _devices;
    private readonly StackPanel _channels = new() { Spacing = 6 };
    private readonly TextBlock _hint = new() { Style = (Style)Application.Current.Resources["DSSmall"], TextWrapping = TextWrapping.Wrap };

    public AudioSettingsPage(AppShell shell, IAudioOutputDeviceCatalog devices)
    {
        _shell = shell;
        _devices = devices;
        var settings = shell.LtcRouting.Settings;

        var enabled = new ToggleSwitch { Header = L.T("Generate LTC"), IsOn = settings.IsEnabled };
        enabled.Toggled += (_, _) => Update(shell.LtcRouting.Settings.SettingEnabled(enabled.IsOn));
        AutomationProperties.SetAutomationId(enabled, "ltcEnableToggle");

        var list = devices.Current();
        var device = new ComboBox { Header = L.T("Output device"), PlaceholderText = L.T("Choose an output…"), MinWidth = 320, ItemsSource = list.Select(d => $"{d.Name} — {d.OutputChannelCount} ch").ToList() };
        device.SelectedIndex = list.ToList().FindIndex(d => d.Uid == settings.DeviceUid);
        device.SelectionChanged += (_, _) =>
        {
            if (device.SelectedIndex >= 0)
            {
                var chosen = list[device.SelectedIndex];
                Update(shell.LtcRouting.Settings.SelectingDevice(chosen.Uid).WithDefaultRoles(chosen.OutputChannelCount));
            }
        };
        AutomationProperties.SetAutomationId(device, "ltcDevicePicker");

        var level = new Slider { Header = L.T("LTC level"), Minimum = 0, Maximum = 1, StepFrequency = 0.01, Value = settings.Amplitude, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        level.ValueChanged += (_, args) => Update(shell.LtcRouting.Settings.SettingAmplitude((float)args.NewValue));

        AutomationProperties.SetAutomationId(_hint, "audioNoTrackChannelsHint");
        RebuildChannels();
        Content = new StackPanel
        {
            Spacing = 10,
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                new TextBlock { Text = L.T("AUDIO"), Style = (Style)Application.Current.Resources["DSSectionHeader"] },
                enabled, device, new TextBlock { Text = L.T("Channel roles"), Style = (Style)Application.Current.Resources["DSLabel"] }, _channels, _hint, level,
                new TextBlock
                {
                    Text = L.T("LTC follows the transport. Speed changes are disabled while it runs."),
                    Style = (Style)Application.Current.Resources["DSSmall"],
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
    }

    private void Update(LtcRoutingSettings settings)
    {
        _shell.LtcRouting.Update(settings);
        RebuildChannels();
    }

    private void RebuildChannels()
    {
        _channels.Children.Clear();
        var settings = _shell.LtcRouting.Settings;
        var count = settings.DeviceUid is { } uid ? _devices.DeviceForUid(uid)?.OutputChannelCount ?? settings.ChannelRoles.Count : 0;
        var roles = Enum.GetValues<ChannelRole>();
        for (var channel = 0; channel < count; channel++)
        {
            var picker = new ComboBox
            {
                Header = L.F("Channel %lld", channel + 1),
                MinWidth = 200,
                ItemsSource = roles.Select(role => L.T(role.DisplayName())).ToList(),
                SelectedIndex = Array.IndexOf(roles, settings.RoleForChannel(channel))
            };
            var index = channel;
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex >= 0)
                {
                    _shell.LtcRouting.Update(_shell.LtcRouting.Settings.Resized(count).Assigning(roles[picker.SelectedIndex], index));
                    UpdateHint();
                }
            };
            _channels.Children.Add(picker);
        }

        UpdateHint();
    }

    private void UpdateHint()
    {
        var hint = AudioRoutingHint.For(_shell.LtcRouting.Settings);
        _hint.Text = hint is null ? string.Empty : L.T(hint);
        _hint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>Settings → MIDI (<c>MIDISettingsView</c>): MTC output destination,
/// a test burst, the MIDI input, and MIDI-learn of GO / Stop / transport.</summary>
public sealed partial class MidiSettingsPage : UserControl
{
    public MidiSettingsPage(AppShell shell, IMidiPortCatalog catalog, MidiLearnSession learn, MidiInput input)
    {
        var mtc = shell.MtcSettings.Settings;
        var enabled = new ToggleSwitch { Header = L.T("Send MIDI Timecode"), IsOn = mtc.IsEnabled };
        enabled.Toggled += (_, _) => shell.MtcSettings.Update(shell.MtcSettings.Settings.SettingEnabled(enabled.IsOn));
        AutomationProperties.SetAutomationId(enabled, "mtcEnableToggle");

        var destinations = catalog.Destinations();
        var destination = new ComboBox { Header = L.T("MTC destination"), PlaceholderText = L.T("Choose a destination…"), MinWidth = 320, ItemsSource = destinations.Select(d => d.Name).ToList() };
        destination.SelectedIndex = destinations.ToList().FindIndex(d => d.Uid == mtc.DestinationUid);
        destination.SelectionChanged += (_, _) =>
        {
            if (destination.SelectedIndex >= 0)
            {
                shell.MtcSettings.Update(shell.MtcSettings.Settings.SelectingDestination(destinations[destination.SelectedIndex].Uid));
            }
        };

        var status = new TextBlock { Style = (Style)Application.Current.Resources["DSSmall"], TextWrapping = TextWrapping.Wrap };
        var test = new Button { Content = L.T("Send Test Timecode") };
        test.Click += (_, _) =>
        {
            if (shell.MtcSettings.Settings.DestinationUid is not { } uid)
            {
                status.Text = L.T("Choose a destination first.");
                return;
            }

            using var output = new MtcOutput(catalog);
            output.SendTestTimecode(Core.Timecode.Create(1, 0, 0, 0, Core.SmpteFramerate.Fps30)!.Value, uid);
            status.Text = output.LastError ?? L.T("Sent a test burst.");
        };

        var sources = catalog.Sources();
        var source = new ComboBox { Header = L.T("MIDI input"), MinWidth = 320, ItemsSource = new[] { L.T("None") }.Concat(sources.Select(s => s.Name)).ToList() };
        source.SelectedIndex = shell.MidiMap.SelectedInputUid is { } selected ? sources.ToList().FindIndex(s => s.Uid == selected) + 1 : 0;
        source.SelectionChanged += (_, _) => shell.MidiMap.SelectInput(source.SelectedIndex <= 0 ? null : sources[source.SelectedIndex - 1].Uid);

        var learnStatus = new TextBlock { Style = (Style)Application.Current.Resources["DSSmall"] };
        var bindings = new StackPanel { Spacing = 4 };
        void RebuildBindings()
        {
            bindings.Children.Clear();
            foreach (var action in new[] { KeymapAction.Go, KeymapAction.Stop, KeymapAction.PlayPause, KeymapAction.StepNextCue, KeymapAction.StepPrevCue, KeymapAction.AddCue })
            {
                var midiAction = MidiAction.Discrete(action);
                var controls = shell.MidiMap.Map.ControlsFor(midiAction);
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = L.T(action.DisplayName()) + (controls.Count > 0 ? "  ·  " + string.Join(", ", controls) : string.Empty),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var learnButton = new Button { Content = learn.Target == midiAction ? L.T("Listening…") : L.T("Learn") };
                learnButton.Click += (_, _) =>
                {
                    learn.Begin(midiAction);
                    learnStatus.Text = L.T("Move a control on your MIDI device…");
                    RebuildBindings();
                };
                var clear = new Button { Content = L.T("Clear"), IsEnabled = controls.Count > 0 };
                clear.Click += (_, _) =>
                {
                    foreach (var control in controls)
                    {
                        shell.MidiMap.Clear(control);
                    }

                    RebuildBindings();
                };
                Grid.SetColumn(learnButton, 1);
                Grid.SetColumn(clear, 2);
                row.Children.Add(learnButton);
                row.Children.Add(clear);
                bindings.Children.Add(row);
            }
        }

        learn.OnLearned = (control, action) => DispatcherQueue.TryEnqueue(() =>
        {
            shell.MidiMap.Learn(control, action);
            learnStatus.Text = L.F("Learned %@", control.ToString());
            RebuildBindings();
        });
        RebuildBindings();

        Content = new StackPanel
        {
            Spacing = 10,
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                new TextBlock { Text = "MIDI TIMECODE", Style = (Style)Application.Current.Resources["DSSectionHeader"] },
                enabled, destination, test, status,
                new TextBlock { Text = L.T("MIDI INPUT"), Style = (Style)Application.Current.Resources["DSSectionHeader"] },
                source, bindings, learnStatus,
                new TextBlock
                {
                    Text = destinations.Count == 0 && sources.Count == 0 ? L.T("No MIDI devices found.") : input.IsConnected ? L.F("Listening on %@", input.ConnectedName ?? string.Empty) : string.Empty,
                    Style = (Style)Application.Current.Resources["DSSmall"]
                }
            }
        };
    }
}
