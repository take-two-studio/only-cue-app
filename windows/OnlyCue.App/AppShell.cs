using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OnlyCue.App.Infrastructure;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Settings;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.App.ViewModels.ShowControl;
using OnlyCue.App.Views;
using OnlyCue.Core.AppModel;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.AppModel.Update;
using OnlyCue.Core.AppModel.Workspace;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Media;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Midi.Ports;
using OnlyCue.Core.Osc;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Settings;
using OnlyCue.Core.Tempo;
using OnlyCue.Platform.Windows.Ltc;
using OnlyCue.Platform.Windows.Media;
using OnlyCue.Platform.Windows.Midi;
using OnlyCue.Platform.Windows.Shell;
using OnlyCue.Services.Net;
using OnlyCue.Services.Settings;
using OnlyCue.Services.Update;

namespace OnlyCue.App;

/// <summary>
/// The composition root and window manager — the Windows counterpart of the
/// macOS <c>OnlyCueApp</c>/<c>DocumentGroup</c>/<c>AppDelegate</c> trio. Owns the
/// app-wide stores and hardware catalogs, opens one <see cref="DocumentWindow"/>
/// per document, and shows the Start page when none is open.
/// </summary>
public sealed class AppShell
{
    private readonly SingleInstance? _instance;
    private readonly List<DocumentWindow> _documents = [];
    private readonly DispatcherQueue _queue;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimerFactory _timers;
    private readonly MediaFoundationAudioDecoder _decoder = new();
    private readonly WasapiAudioOutputDeviceCatalog _audioDevices = new();
    private readonly WasapiDefaultAudioOutput _defaultOutput = new();
    private readonly WinmmMidiPortCatalog _midiCatalog = new();
    private readonly MidiLearnSession _midiLearn = new();
    private readonly MidiInput _midiInput;
    private readonly MidiInputRouter _midiRouter;
    private StartWindow? _start;
    private SettingsWindow? _settingsWindow;
    private MiniPlayerWindow? _mini;
    private readonly HashSet<DocumentWindow> _collapsed = [];
    private DocumentWindow? _active;

    public AppShell(bool isUiTest, SingleInstance? instance)
    {
        _instance = instance;
        IsUiTest = isUiTest;
        _queue = DispatcherQueue.GetForCurrentThread();
        _dispatcher = new WinUiDispatcher(_queue);
        _timers = new WinUiTimerFactory(_queue);

        // UI-test launches never touch (or depend on) the developer's settings.
        Settings = isUiTest ? new InMemorySettingsStore() : new JsonFileSettingsStore();
        if (isUiTest)
        {
            Settings.SetBool("didShowFirstLaunchNudge", true);
        }

        L.Language = LanguagePreference.Current(Settings) switch
        {
            AppLanguage.TraditionalChinese => "zh-Hant",
            AppLanguage.English => "en",
            _ => System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : "en"
        };

        Keymap = new KeymapStore(Settings);
        Recents = new RecentProjectsStore(Settings);
        OscSettings = new OscServerSettingsStore(Settings);
        Ma2Connection = new Ma2ConnectionStore(Settings);
        Ma2Services = new Ma2Services(Ma2Connection, (host, port) => new Ma2TelnetClient(new Ma2TelnetConfiguration(host, port)));
        LtcRouting = new LtcRoutingStore(Settings);
        MtcSettings = new MtcOutputStore(Settings);
        MidiMap = new MidiMapStore(Settings);
        Workspaces = new WorkspaceLayoutStore(Settings);
        Osc = new OscControlHost(new OscUdpServer(), OscSettings, _dispatcher, () => _active?.ViewModel);

        _midiInput = new MidiInput(_midiCatalog);
        _midiRouter = new MidiInputRouter(MidiMap, _midiLearn, MidiSnapshot, effect => _dispatcher.Post(() => ApplyMidi(effect)));
        // winmm delivers on its driver thread; the router reads the player
        // engine (whose Refresh raises engine events), so hop to the UI thread
        // before touching anything.
        _midiInput.MessageReceived += (_, message) => _dispatcher.Post(() =>
        {
            _midiRouter.Receive(message.Bytes);
            MidiActivity?.Invoke();
        });
        _midiInput.Start(MidiMap.SelectedInputUid);
        MidiMap.Changed += (_, _) => _midiInput.Start(MidiMap.SelectedInputUid);
        LtcRouting.SettingsChanged += (_, _) => UpdateInterlock();
        MtcSettings.Changed += (_, _) => UpdateInterlock();
    }

    public bool IsUiTest { get; }

    public ISettingsStore Settings { get; }

    public KeymapStore Keymap { get; }

    public RecentProjectsStore Recents { get; }

    public OscServerSettingsStore OscSettings { get; }

    public OscControlHost? Osc { get; }

    public Ma2ConnectionStore Ma2Connection { get; }

    public Ma2Services Ma2Services { get; }

    public LtcRoutingStore LtcRouting { get; }

    public MtcOutputStore MtcSettings { get; }

    public MidiMapStore MidiMap { get; }

    /// <summary>Workspace presets, shared by every document window (app
    /// settings, never the document).</summary>
    public WorkspaceLayoutStore Workspaces { get; }

    public event Action? MidiActivity;

    // MARK: - Launch

    public async Task LaunchAsync(IReadOnlyList<string> paths)
    {
        if (!await OpenPathsAsync(paths))
        {
            ShowStart();
        }

        if (!IsUiTest)
        {
            _ = CheckForUpdatesAsync(interactive: false);
        }
    }

    /// <summary>A later launch (#933): opens its documents here and comes to the front.
    /// Without documents, shows what is already open.</summary>
    public async Task ActivateAsync(IReadOnlyList<string> paths)
    {
        if (!await OpenPathsAsync(paths))
        {
            if (_documents.Count > 0)
            {
                ShowMainWindow();
            }
            else
            {
                ShowStart();
            }
        }

        if (((Window?)_active ?? _start) is { } window)
        {
            WindowFocus.BringToFront(window);
        }
    }

    private async Task<bool> OpenPathsAsync(IReadOnlyList<string> paths)
    {
        var opened = false;
        foreach (var path in paths.Where(File.Exists))
        {
            opened |= await OpenPathAsync(path);
        }

        return opened;
    }

    public void ShowStart()
    {
        if (_start is null)
        {
            _start = new StartWindow(this, new StartViewModel(Recents));
            _start.Closed += (_, _) => _start = null;
        }

        _start.Activate();
    }

    private void HideStart()
    {
        var start = _start;
        _start = null;
        start?.Close();
    }

    // MARK: - Documents

    /// <summary>Every open project, also while its window is hidden for the Mini Player.</summary>
    public IReadOnlyList<DocumentViewModel> OpenDocuments() => [.. _documents.Select(window => window.ViewModel)];

    public void NewDocument() => OpenWindow(TemplateStore.NewDocument(), null);

    public async Task NewFromTemplateAsync()
    {
        var dialogs = DialogsForActive();
        var path = await dialogs.PickOpenFileAsync(L.T("New from Template…"), [TemplateActions.Filter]);
        if (path is null)
        {
            return;
        }

        try
        {
            TemplateStore.PendingNewDocumentTemplate = TemplateStore.LoadFile(path);
            NewDocument();
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or InvalidDataException)
        {
            await dialogs.AlertAsync(L.T("The template could not be loaded."), exception.Message);
        }
    }

    public async Task OpenAsync()
    {
        var path = await DialogsForActive().PickOpenFileAsync(L.T("Open…"), [DocumentViewModel.CuelistFilter]);
        if (path is not null)
        {
            await OpenPathAsync(path);
        }
    }

    public async Task<bool> OpenPathAsync(string path)
    {
        var existing = _documents.FirstOrDefault(window =>
            string.Equals(window.ViewModel.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (_collapsed.Remove(existing))
            {
                existing.AppWindow.Show();
            }

            existing.Activate();
            _active = existing;
            return true;
        }

        try
        {
            var model = CueListDocument.DecodeModel(await File.ReadAllBytesAsync(path));
            Recents.NoteOpened(path);
            OpenWindow(new CueListDocument(model), path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException
                                              or InvalidDataException or NotSupportedException)
        {
            Recents.Remove(path);
            await DialogsForActive().AlertAsync(
                L.F("The document “%@” could not be opened.", Path.GetFileName(path)),
                exception.Message);
            return false;
        }
    }

    private IDialogService DialogsForActive() =>
        (IDialogService?)_active?.Dialogs ?? new WinUiDialogService((Window?)_start ?? _documents.FirstOrDefault() ?? (Window)EnsureStart());

    private StartWindow EnsureStart()
    {
        ShowStart();
        return _start!;
    }

    private DocumentWindow OpenWindow(CueListDocument document, string? path)
    {
        var dialogs = new DialogProxy();
        var engine = new PlayerEngineAdapter();
        DocumentViewModel? owner = null;
        var striped = new StripedTimecodeResolver(
            new LtcAudioReader(new AudioSampleReader(_decoder)),
            StripedTimecodeCache.Shared,
            item => MediaRelocator.Resolve(item.Media, owner?.DocumentDirectory));
        var services = new DocumentServices(dialogs, _dispatcher, _timers, engine, new RelocatorPathResolver(),
            new WaveformProvider(_decoder), Settings, striped, StripedTimecodeCache.Shared);
        var viewModel = owner = new DocumentViewModel(document, path, services);
        var window = new DocumentWindow(viewModel, this);
        dialogs.Target = window.Dialogs;
        var outputs = new DocumentOutputs(this, viewModel, engine);
        window.BeforeDispose = outputs.Dispose;

        var probe = new MediaProbeAdapter(new WindowsMediaProbe(_decoder));
        viewModel.MediaLibrary.Importer = async paths =>
        {
            try
            {
                await MediaImporter.ImportMedia(paths, document, probe, null, viewModel.Undo);
                return null;
            }
            catch (MediaImportException exception)
            {
                return exception.Message;
            }
        };
        viewModel.MediaLibrary.Relinker = async (itemId, newPath) =>
        {
            try
            {
                await MediaImporter.RelinkMedia(newPath, itemId, document, probe, null, viewModel.Undo);
                StripedTimecodeCache.Shared.Invalidate(itemId);
                return true;
            }
            catch (MediaImportException exception)
            {
                await dialogs.AlertAsync(L.T("Unsupported file"), exception.Message);
                return false;
            }
        };
        viewModel.Saved += (_, savedPath) => Recents.NoteOpened(savedPath);

        _documents.Add(window);
        _active = window;
        UpdateInterlock();
        window.Activate();
        HideStart();
        _ = viewModel.ReloadActiveAsync();
        window.DispatcherQueue.TryEnqueue(() => _ = window.Sheets.ShowFirstLaunchAsync());
        return window;
    }

    public void NoteActive(DocumentWindow window)
    {
        _active = window;
        _mini?.Attach(window.ViewModel);
    }

    public void NoteClosed(DocumentWindow window)
    {
        _documents.Remove(window);
        _collapsed.Remove(window);
        if (ReferenceEquals(_active, window))
        {
            _active = _documents.LastOrDefault();
        }

        _mini?.Attach(_active?.ViewModel);
        if (_documents.Count == 0 && !_exiting)
        {
            ShowStart();
        }
    }

    private bool _exiting;

    public async void Exit()
    {
        if (await CloseAllDocumentsAsync())
        {
            Shutdown();
        }
    }

    /// <summary>Asks every document to close (save prompts included). Returns
    /// false — leaving the rest open — as soon as one is cancelled.</summary>
    private async Task<bool> CloseAllDocumentsAsync()
    {
        // Windows collapsed into the Mini Player must be visible for their save prompts.
        ShowMainWindow();
        _exiting = true;
        foreach (var window in _documents.ToList())
        {
            window.Activate();
            if (!await window.ViewModel.ConfirmCloseAsync())
            {
                _exiting = false;
                return false;
            }

            window.CloseConfirmed();
        }

        return true;
    }

    private void Shutdown()
    {
        _settingsWindow?.Close();
        _mini?.Close();
        _start?.Close();
        Osc?.Dispose();
        _midiInput.Dispose();
        _midiCatalog.Dispose();
        _defaultOutput.Dispose();
        Application.Current.Exit();
    }

    /// <summary>Relaunches (Language change). The new instance starts only after
    /// every document agreed to close, so a cancelled save prompt never leaves
    /// two instances running. It keeps this one's switches, not its documents.</summary>
    public async void Relaunch()
    {
        if (!await CloseAllDocumentsAsync())
        {
            return;
        }

        // Otherwise the new copy would hand over to this one, which is closing.
        _instance?.Dispose();
        if (Environment.ProcessPath is { } exe)
        {
            Process.Start(new ProcessStartInfo(exe, Environment.GetCommandLineArgs().Skip(1).Where(LaunchOptions.IsSwitch)) { UseShellExecute = false });
        }

        Shutdown();
    }

    // MARK: - App windows

    public void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        _settingsWindow.Activate();
    }

    public void ToggleMiniPlayer(DocumentWindow window)
    {
        if (_mini is not null)
        {
            _mini.Close();
            return;
        }

        var mini = _mini = new MiniPlayerWindow(this);
        mini.Closed += (_, _) =>
        {
            if (ReferenceEquals(_mini, mini))
            {
                _mini = null;
            }

            // A document never ends up with no visible surface (#743).
            if (MiniPlayerCollapse.OnMiniClose(_collapsed.Count > 0) == MiniPlayerMiniCloseOutcome.RestoreMainWindow)
            {
                ShowMainWindow();
            }
        };
        mini.Attach(window.ViewModel);
        mini.Activate();
    }

    /// <summary>Whether the Mini Player is on screen.</summary>
    public bool IsMiniPlayerVisible => _mini is not null;

    /// <summary>
    /// Closing a main window while the Mini Player is visible hides it instead
    /// (#743): playback keeps running and the Mini Player follows that document.
    /// Returns whether the window collapsed (and so must not close). Mirrors
    /// Swift <c>DocumentView.collapseMainWindow</c>.
    /// </summary>
    public bool TryCollapseToMini(DocumentWindow window)
    {
        // Never hide a window that is showing a sheet: its dialog would hold the
        // app-wide dialog gate out of sight.
        if (WinUiDialogService.IsDialogOpen)
        {
            return false;
        }

        if (_mini is not { } mini || MiniPlayerCollapse.OnMainWindowClose(miniVisible: true) != MiniPlayerCloseOutcome.CollapseToMini)
        {
            return false;
        }

        _collapsed.Add(window);
        window.AppWindow.Hide();
        _active = window;
        mini.Attach(window.ViewModel);
        mini.Activate();
        return true;
    }

    /// <summary>View ▸ Show Main Window (and the Mini Player's close): brings
    /// back every main window collapsed into the Mini Player, or raises the
    /// active one. Mirrors Swift <c>DocumentView.restoreMainWindow</c>.</summary>
    public void ShowMainWindow()
    {
        var collapsed = _collapsed.ToList();
        _collapsed.Clear();
        foreach (var window in collapsed)
        {
            window.AppWindow.Show();
            window.Activate();
        }

        if (collapsed.Count == 0)
        {
            _active?.Activate();
        }
    }

    private readonly WindowsVideoPosterGenerator _posters = new();

    /// <summary>A video's poster frame (PNG), cached; <c>null</c> if it can't be read.</summary>
    public async Task<byte[]?> PosterAsync(string path)
    {
        try
        {
            return await _posters.PosterAsync(path, 640);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>After the appearance sheet: every window restyles its HUD.</summary>
    public void NotesOverlayChanged()
    {
        foreach (var window in _documents)
        {
            window.ViewModel.ReloadOverlayPreferences();
        }
    }

    public async Task ShowAboutAsync()
    {
        if (_active is null)
        {
            return;
        }

        await _active.Dialogs.AlertAsync(
            "OnlyCue " + AppVersion.CurrentString,
            L.T("Plan and run lighting cues against your media.") + "\n\n© Take Two Studio · Apache-2.0\nInter typeface © The Inter Project Authors (OFL).");
    }

    // MARK: - Updates (spec W7)

    public async Task CheckForUpdatesAsync(bool interactive)
    {
        var checker = new UpdateChecker(AppVersion.Current, new GitHubLatestReleaseSource());
        var presenter = new UpdateCheckPresenter(checker, AppVersion.CurrentString, async alert =>
        {
            if (!interactive && alert.Buttons.All(button => button is not UpdateAlertButton.Download))
            {
                return;
            }

            var window = (Window?)_active ?? _start;
            if (window?.Content?.XamlRoot is not { } root)
            {
                return;
            }

            var dialog = new ContentDialog
            {
                Title = L.T(alert.MessageText),
                Content = new TextBlock { Text = alert.InformativeText, TextWrapping = TextWrapping.Wrap },
                XamlRoot = root,
                RequestedTheme = ElementTheme.Dark
            };
            var buttons = alert.Buttons.ToList();
            if (buttons.Count > 0)
            {
                dialog.PrimaryButtonText = L.T(UpdateAlert.ButtonTitle(buttons[0]));
            }

            if (buttons.Count > 1)
            {
                dialog.SecondaryButtonText = L.T(UpdateAlert.ButtonTitle(buttons[1]));
            }

            if (buttons.Count > 2)
            {
                dialog.CloseButtonText = L.T(UpdateAlert.ButtonTitle(buttons[2]));
            }

            // Through the shared gate: a relink prompt may be open at launch.
            var result = await new WinUiDialogService(window).ShowAsync(dialog);
            var chosen = result switch
            {
                ContentDialogResult.Primary when buttons.Count > 0 => buttons[0],
                ContentDialogResult.Secondary when buttons.Count > 1 => buttons[1],
                _ => (UpdateAlertButton?)null
            };
            if (chosen is { } button && alert.UrlFor(button) is { } url)
            {
                Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
            }
        });
        await presenter.RunAsync();
    }

    // MARK: - grandMA2

    public async Task<IReadOnlyList<string>> ScanForConsolesAsync(CancellationToken cancellationToken) =>
        (await Ma2ConsoleDiscovery.ScanAsync(cancellationToken)).Select(console => console.Host).ToList();

    public IReadOnlyList<string> LocalAddresses() => Ma2ConsoleDiscovery.LocalInterfaceIPs();

    // MARK: - OSC / MIDI

    public string OscStatusText() => Osc is null
        ? string.Empty
        : Osc.Server.LastError ?? L.T(OscMonitorText.StatusText(Osc.Server.IsListening, Osc.Server.BoundPort ?? OscSettings.Port));

    private MidiEngineSnapshot MidiSnapshot()
    {
        var engine = _active?.ViewModel.Engine;
        return new MidiEngineSnapshot(engine?.CurrentTime ?? 0, engine?.Duration ?? 0,
            (float)DocumentViewModel.MinimumRate, (float)DocumentViewModel.MaximumRate);
    }

    private void ApplyMidi(MidiEffect effect)
    {
        if (_active?.ViewModel is not { } document)
        {
            return;
        }

        switch (effect)
        {
            case MidiEffect.Seek seek:
                _ = document.SeekAsync(seek.Time);
                break;
            case MidiEffect.SetRate rate when !document.TimecodeOutputEngaged:
                document.Engine.Rate = rate.Rate;
                document.Transport.Refresh();
                break;
            case MidiEffect.SetLtcLevel level:
                LtcRouting.Update(LtcRouting.Settings.SettingAmplitude(level.Level));
                break;
            case MidiEffect.Keymap keymap:
                // External GO (#699) is not mode-gated: the operator fired it on purpose.
                if (keymap.Action == KeymapAction.Go)
                {
                    _ = document.GoAsync();
                }
                else
                {
                    _ = document.PerformAsync(keymap.Action);
                }

                break;
        }
    }

    public IReadOnlyList<string> MidiMonitorLines() => _midiInput.RecentMessages;

    public string MidiStatusText() => _midiInput.IsConnected
        ? L.F("Listening on %@", _midiInput.ConnectedName ?? string.Empty)
        : _midiInput.LastError ?? L.T("No MIDI input selected.");

    public IReadOnlyList<(string Title, string Chord)> ShortcutRows() =>
        KeymapActions.All.Select(action => (L.T(action.DisplayName()), Keymap.ChordFor(action).WindowsDisplayString)).ToList();

    // MARK: - Timecode output

    private void UpdateInterlock()
    {
        var engaged = LtcRouting.Settings.IsComplete || MtcSettings.Settings.IsComplete;
        foreach (var window in _documents)
        {
            window.ViewModel.TimecodeOutputEngaged = engaged;
        }
    }

    public Func<Task<double?>>? TempoDetectorFor(DocumentViewModel document, Guid cueId)
    {
        if (document.ActiveItem is not { } item || document.Services.PathResolver.Resolve(item, document.DocumentDirectory) is not { } path)
        {
            return null;
        }

        return async () =>
        {
            var cue = item.Cues.FirstOrDefault(candidate => candidate.Id == cueId);
            if (cue is null)
            {
                return null;
            }

            var next = item.Cues.Where(candidate => candidate.Time > cue.Time).Select(candidate => candidate.Time).DefaultIfEmpty(item.Media.Duration).Min();
            var end = Math.Min(next, cue.Time + 30);
            var detect = new CueTempoDetect(new AudioSampleReader(_decoder), new SpectralFluxTempoAnalyzer());
            var outcome = await detect.DetectAsync(path, new AudioTimeRange(cue.Time, Math.Max(end, cue.Time + 4)), cue.BeatsPerBar ?? 4);
            return outcome.Estimate?.Bpm;
        };
    }

    // MARK: - Settings pages that need hardware

    public UIElement BuildAudioSettings() => new AudioSettingsPage(this, _audioDevices);

    public UIElement BuildMidiSettings() => new MidiSettingsPage(this, _midiCatalog, _midiLearn, _midiInput);

    /// <summary>The LTC and MTC output hosts for one document window
    /// (<c>.ltcOutput</c> / <c>.mtcOutput</c> modifiers on macOS). The striped
    /// track comes from the document's own detection, so a file is decoded once.</summary>
    private sealed class DocumentOutputs : IDisposable
    {
        private readonly AppShell _shell;
        private readonly DocumentViewModel _document;
        private readonly LtcAudioOutput _ltcOutput;
        private readonly MtcOutput _mtcOutput;
        private readonly LtcOutputHost _ltc;
        private readonly MtcOutputHost _mtc;
        private Guid? _activeId;
        private Core.SmpteFramerate _framerate;
        private (bool Muted, bool Original, string Selection)? _itemFlags;
        private int _tick;

        public DocumentOutputs(AppShell shell, DocumentViewModel document, PlayerEngineAdapter engine)
        {
            _shell = shell;
            _document = document;
            var hostDocument = new OutputHostDocument(document.Document);
            _ltcOutput = new LtcAudioOutput(new WasapiRenderStreamFactory());
            _mtcOutput = new MtcOutput(shell._midiCatalog);
            _ltc = new LtcOutputHost(engine.Inner, _ltcOutput, shell.LtcRouting, hostDocument, defaultOutput: shell._defaultOutput);
            _mtc = new MtcOutputHost(engine.Inner, _mtcOutput, shell.MtcSettings, hostDocument);
            _activeId = document.Model.ActiveItemId;
            _framerate = document.Model.TimecodeSettings.Framerate;
            _itemFlags = Flags();
            document.Document.Changed += OnChanged;
            document.Timecode.TrackChanged += OnTrackChanged;
            document.TimeTick += OnTimeTick;
            shell.LtcRouting.SettingsChanged += OnRoutingChanged;
            document.LtcOutputEnabled = shell.LtcRouting.Settings.IsEnabled;
            Report();
        }

        private (bool, bool, string)? Flags() => _document.ActiveItem is { } item
            ? (item.LtcMuted, item.PlaysOriginalSourceAudio, item.LtcChannelSelection.RawValue)
            : null;

        private void OnTrackChanged(object? sender, EventArgs e)
        {
            // A run starts by publishing "no track"; hand the output the remembered
            // fallback meanwhile, or the LTC tone leaks into music-only playback
            // until the scan finishes (as LtcOutputHost.OnActiveItemChanged does).
            var item = _document.ActiveItem;
            _ltc.SetStripedTrack(_document.Timecode.Track
                ?? LtcFallback.Resolve(null, item?.RememberedLtc, item?.LtcChannelSelection ?? Core.Document.LtcChannelSelection.Auto));
            _ltc.OnExcludedChannelInputsChanged();
        }

        private void OnRoutingChanged(object? sender, LtcRoutingSettings settings) =>
            _shell._dispatcher.Post(() =>
            {
                _document.LtcOutputEnabled = settings.IsEnabled;
                Report();
            });

        private void OnTimeTick(object? sender, double time)
        {
            if (++_tick % 6 == 0)
            {
                Report();
            }
        }

        private void Report() => _document.UpdateOutputStatus(new OutputStatusInput(
            _shell.LtcRouting.Settings.IsEnabled, _shell.LtcRouting.Settings.IsComplete, _ltcOutput.IsRunning, _ltcOutput.LastError,
            _shell.MtcSettings.Settings.IsEnabled, _shell.MtcSettings.Settings.IsComplete, _mtcOutput.IsRunning, _mtcOutput.LastError));

        private void OnChanged(object? sender, EventArgs e)
        {
            if (_document.Model.ActiveItemId != _activeId)
            {
                _activeId = _document.Model.ActiveItemId;
                _ltc.OnActiveItemChanged();
                _mtc.OnActiveItemChanged();
            }

            if (_document.Model.TimecodeSettings.Framerate != _framerate)
            {
                _framerate = _document.Model.TimecodeSettings.Framerate;
                _ltc.OnTimecodeSettingsChanged();
                _mtc.OnTimecodeSettingsChanged();
            }

            var flags = Flags();
            if (flags != _itemFlags)
            {
                _itemFlags = flags;
                _ltc.OnActiveItemLtcMutedChanged();
                _ltc.OnExcludedChannelInputsChanged();
            }
        }

        public void Dispose()
        {
            _document.Document.Changed -= OnChanged;
            _document.Timecode.TrackChanged -= OnTrackChanged;
            _document.TimeTick -= OnTimeTick;
            _shell.LtcRouting.SettingsChanged -= OnRoutingChanged;
            _ltc.Dispose();
            _mtc.Dispose();
            _mtcOutput.Dispose();
        }
    }

    /// <summary>Lets the view model be built before its window exists.</summary>
    private sealed class DialogProxy : IDialogService
    {
        public IDialogService? Target { get; set; }

        private IDialogService T => Target ?? throw new InvalidOperationException("Dialog target not set.");

        public Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters) => T.PickOpenFileAsync(title, filters);

        public Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, IReadOnlyList<FileTypeFilter> filters) => T.PickOpenFilesAsync(title, filters);

        public Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters) =>
            T.PickSaveFileAsync(title, suggestedFileName, filters);

        public Task<string?> PickFolderAsync(string title) => T.PickFolderAsync(title);

        public Task AlertAsync(string title, string message) => T.AlertAsync(title, message);

        public Task<bool> ConfirmAsync(string title, string message, string primaryButton, string closeButton) =>
            T.ConfirmAsync(title, message, primaryButton, closeButton);

        public Task<DialogChoice> ChooseAsync(string title, string message, string primaryButton, string secondaryButton, string closeButton) =>
            T.ChooseAsync(title, message, primaryButton, secondaryButton, closeButton);

        public Task<SaveChangesChoice> AskSaveChangesAsync(string documentName) => T.AskSaveChangesAsync(documentName);
    }
}
