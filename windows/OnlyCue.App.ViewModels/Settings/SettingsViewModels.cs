using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.AppModel;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Osc;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Settings;

/// <summary>Settings → General (<c>GeneralSettingsView</c>): language, which
/// takes effect after a restart (as on macOS).</summary>
public sealed partial class GeneralSettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private readonly AppLanguage _launchedWith;

    public GeneralSettingsViewModel(ISettingsStore settings)
    {
        _settings = settings;
        _launchedWith = LanguagePreference.Current(settings);
        _selectedLanguage = _launchedWith;
    }

    public IReadOnlyList<AppLanguage> Languages => AppLanguages.All;

    public static string LanguageName(AppLanguage language) => language switch
    {
        AppLanguage.English => "English",
        AppLanguage.TraditionalChinese => "繁體中文",
        _ => L.T("System")
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRestart))]
    private AppLanguage _selectedLanguage;

    public bool NeedsRestart => SelectedLanguage != _launchedWith;

    public string RestartNote => L.T("Changing the language takes effect after OnlyCue restarts.");

    partial void OnSelectedLanguageChanged(AppLanguage value) => LanguagePreference.Set(value, _settings);
}

/// <summary>What Settings → Audio says about the channel roles; <c>null</c> when they need no
/// comment. Mirrors <c>routingStatusCard</c> in Swift <c>AudioSettingsView</c>.</summary>
public static class AudioRoutingHint
{
    public static string? For(LtcRoutingSettings settings) => settings.LtcChannels.Count > 0 && !settings.HasTrackChannels
        ? "No channel is assigned to Track L / Track R — the media’s audio will be silent on this device while LTC is on."
        : null;
}

/// <summary>One keymap row in Settings → Keyboard.</summary>
public sealed record KeymapRow(KeymapAction Action, string Title, string ChordText, bool IsCustom, bool HasConflict, bool IsRecording);

/// <summary>Settings → Keyboard (<c>KeyboardSettingsView</c>): click a
/// shortcut to record, Esc cancels, per-row reset and Reset All.</summary>
public sealed partial class KeyboardSettingsViewModel : ObservableObject
{
    private readonly KeymapStore _store;

    public KeyboardSettingsViewModel(KeymapStore store)
    {
        _store = store;
        Refresh();
    }

    public ObservableCollection<KeymapRow> Rows { get; } = [];

    [ObservableProperty]
    private KeymapAction? _recordingAction;

    [ObservableProperty]
    private string _conflictText = string.Empty;

    public bool IsRecording => RecordingAction is not null;

    public string NoConflictsText => L.T("No conflicts");

    public string Instructions => L.T("Click a shortcut to record a new key combination. Press Esc to cancel.");

    public void Refresh()
    {
        var keymap = _store.Keymap;
        var conflicts = keymap.Conflicts();
        var conflicted = conflicts.Values.SelectMany(actions => actions).ToHashSet();
        Rows.Clear();
        foreach (var action in KeymapActions.All)
        {
            var chord = keymap.ChordFor(action);
            var isRecording = action == RecordingAction;
            Rows.Add(new KeymapRow(
                action,
                L.T(action.DisplayName()),
                isRecording ? L.T("Press a shortcut…") : chord.WindowsDisplayString,
                chord != Keymap.Default.ChordFor(action),
                conflicted.Contains(action),
                isRecording));
        }

        ConflictText = conflicts.Count == 0
            ? NoConflictsText
            : string.Join("\n", conflicts.Select(pair =>
                pair.Key.WindowsDisplayString + ": " + string.Join(", ", pair.Value.Select(action => L.T(action.DisplayName())))));
        OnPropertyChanged(nameof(IsRecording));
    }

    public void BeginRecording(KeymapAction action)
    {
        RecordingAction = action;
        Refresh();
    }

    public void CancelRecording()
    {
        RecordingAction = null;
        Refresh();
    }

    public void Record(KeyChord chord)
    {
        if (RecordingAction is { } action)
        {
            _store.Rebind(action, chord);
        }

        RecordingAction = null;
        Refresh();
    }

    public void Reset(KeymapAction action)
    {
        _store.ResetToDefault(action);
        Refresh();
    }

    public void ResetAll()
    {
        _store.ResetAll();
        Refresh();
    }
}

/// <summary>Settings → OSC (<c>OSCSettingsView</c>).</summary>
public sealed partial class OscSettingsViewModel : ObservableObject
{
    private readonly OscServerSettingsStore _store;
    private readonly IOscServer? _server;

    public OscSettingsViewModel(OscServerSettingsStore store, IOscServer? server)
    {
        _store = store;
        _server = server;
        _enabled = store.Enabled;
        _portText = store.Port.ToString(CultureInfo.InvariantCulture);
        if (server is not null)
        {
            server.StateChanged += (_, _) => OnPropertyChanged(nameof(StatusText));
        }
    }

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    private string _portText;

    [ObservableProperty]
    private string? _portError;

    public IReadOnlyList<OscAddressEntry> Addresses => OscSupportedAddresses.All;

    public string StatusText => _server is null
        ? string.Empty
        : _server.LastError ?? OscMonitorText.StatusText(_server.IsListening, _server.BoundPort ?? _store.Port);

    partial void OnEnabledChanged(bool value) => _store.Enabled = value;

    public bool CommitPort()
    {
        if (!int.TryParse(PortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            PortError = L.T("Enter a port between 1 and 65535.");
            return false;
        }

        PortError = null;
        _store.Port = port;
        OnPropertyChanged(nameof(StatusText));
        return true;
    }
}

/// <summary>Settings → grandMA2 (<c>MA2SettingsView</c>): console host/port and
/// the subnet scan that fills an empty host.</summary>
public sealed partial class Ma2SettingsViewModel : ObservableObject
{
    private readonly Ma2ConnectionStore _store;
    private readonly Func<CancellationToken, Task<IReadOnlyList<string>>> _scan;
    private readonly Func<IReadOnlyList<string>> _localAddresses;

    public Ma2SettingsViewModel(
        Ma2ConnectionStore store,
        Func<CancellationToken, Task<IReadOnlyList<string>>> scan,
        Func<IReadOnlyList<string>> localAddresses)
    {
        _store = store;
        _scan = scan;
        _localAddresses = localAddresses;
        _host = store.Host;
        _portText = store.Port.ToString(CultureInfo.InvariantCulture);
    }

    [ObservableProperty]
    private string _host;

    [ObservableProperty]
    private string _portText;

    [ObservableProperty]
    private string? _note;

    [ObservableProperty]
    private bool _isScanning;

    public bool Commit()
    {
        if (!int.TryParse(PortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            || !Ma2ConnectionSettings.IsValidPort(port))
        {
            Note = L.T("Enter a port between 1 and 65535.");
            return false;
        }

        _store.Host = Host.Trim();
        _store.Port = port;
        Note = null;
        return true;
    }

    public async Task ScanAsync(CancellationToken cancellationToken = default)
    {
        IsScanning = true;
        try
        {
            var found = (await _scan(cancellationToken)).Select(host => new Ma2Console(host, null)).ToList();
            var subnets = Ma2ConsoleScanner.Subnets(_localAddresses());
            var (host, note) = Ma2ConsoleScanner.ApplyScanResult(found, subnets, _store.Host);
            Host = host;
            _store.Host = host;
            Note = note is null ? null : L.T(note);
        }
        finally
        {
            IsScanning = false;
        }
    }
}

/// <summary>The Start page (<c>StartView</c>): new, new from template, open,
/// and the recent projects that still exist.</summary>
public sealed partial class StartViewModel : ObservableObject, IDisposable
{
    private readonly RecentProjectsStore _recents;

    public StartViewModel(RecentProjectsStore recents)
    {
        _recents = recents;
        _recents.Changed += OnRecentsChanged;
        Refresh();
    }

    public ObservableCollection<RecentProject> Recents { get; } = [];

    public bool HasRecents => Recents.Count > 0;

    public void Refresh()
    {
        Recents.Clear();
        foreach (var recent in _recents.Load().Where(recent => recent.Exists))
        {
            Recents.Add(recent);
        }

        OnPropertyChanged(nameof(HasRecents));
    }

    public void Forget(string path) => _recents.Remove(path);

    private void OnRecentsChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>The store outlives every Start window; detach when one closes.</summary>
    public void Dispose() => _recents.Changed -= OnRecentsChanged;
}
