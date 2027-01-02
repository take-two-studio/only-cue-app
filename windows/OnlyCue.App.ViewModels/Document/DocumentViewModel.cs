using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Services.Export;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>
/// One document window. Mirrors the state and handlers of the macOS
/// <c>DocumentView</c> family; every model mutation goes through the
/// <c>CueCommands</c> seam (CLAUDE.md "No direct mutations of ProjectModel").
/// </summary>
public sealed partial class DocumentViewModel : ObservableObject, IDisposable
{
    public static readonly FileTypeFilter CuelistFilter = new("OnlyCue Document", [".cuelist"]);

    private readonly IUiTimer _ticker;
    /// <summary>NSDocument change count: +1 per step done or redone, −1 per undo.
    /// Clean exactly at 0 (the save point). Unreachable once a new step is
    /// taken from below the save point, as on macOS.</summary>
    private int _changeCount;
    private CancellationTokenSource? _loadCancellation;
    private Guid? _loadedItemId;
    private double _lastTickTime;

    public DocumentViewModel(CueListDocument document, string? filePath, DocumentServices services)
    {
        Document = document;
        Services = services;
        _filePath = filePath;
        Undo.StepChanged += OnUndoStep;

        CueList = new CueListViewModel(this);
        MediaLibrary = new MediaLibraryViewModel(this);
        Transport = new TransportViewModel(this);
        Waveform = new WaveformViewModel(this);
        Lyrics = new LyricsViewModel(this);
        Timecode = new TimecodeViewModel(this, services.StripedTimecode, services.StripedCache);
        Timecode.TrackChanged += (_, _) => OnTimecodeTrackChanged();
        CueList.SelectionChanged += (_, _) =>
        {
            if (CueList.SoleSelectedId is { } id && ActiveItem?.Cues.FirstOrDefault(cue => cue.Id == id) is { } cue)
            {
                Waveform.Reveal(cue.Time);
            }
        };

        Document.Changed += OnDocumentChanged;
        Undo.Changed += OnUndoChanged;
        Services.Engine.StateChanged += OnEngineStateChanged;
        Services.Engine.MediaEnded += OnEngineMediaEnded;

        _ticker = Services.Timers.Create(TimeSpan.FromMilliseconds(33));
        _ticker.Tick += (_, _) => OnTick();
        _ticker.Start();
        ReloadOverlayPreferences();

        RefreshAll();
    }

    public CueListDocument Document { get; }

    public UndoManager Undo { get; } = new();

    public DocumentServices Services { get; }

    public IPlaybackEngine Engine => Services.Engine;

    public CueListViewModel CueList { get; }

    public MediaLibraryViewModel MediaLibrary { get; }

    public TransportViewModel Transport { get; }

    public WaveformViewModel Waveform { get; }

    public LyricsViewModel Lyrics { get; }

    public TimecodeViewModel Timecode { get; }

    /// <summary>Whether LTC output is enabled in Settings → Audio (set by the app);
    /// shows the LTC strip and the SMPTE readout.</summary>
    [ObservableProperty]
    private bool _ltcOutputEnabled;

    partial void OnLtcOutputEnabledChanged(bool value)
    {
        Timecode.OnDocumentChanged();
        Waveform.RefreshMarkers();
        Timecode.Tick(Engine.CurrentTime);
    }

    public ProjectModel Model => Document.Model;

    public MediaItem? ActiveItem => Model.ActiveItem;

    public bool HasActiveItem => ActiveItem is not null;

    /// <summary>The folder of the saved document, used to resolve bundle-relative
    /// and sibling media (spec W3).</summary>
    public string? DocumentDirectory => FilePath is null ? null : Path.GetDirectoryName(FilePath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName), nameof(WindowTitle))]
    private string? _filePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isDirty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(IsShowMode), nameof(IsCueMode), nameof(IsLyricMode), nameof(CanCreateCue))]
    private EditorModeKind _editorMode = EditorModeKind.Cue;

    [ObservableProperty]
    private bool _pauseAtEachCue;

    [ObservableProperty]
    private bool _showNotesOverlay;

    [ObservableProperty]
    private bool _showLyricsOverlay;

    [ObservableProperty]
    private bool _showTimelineBreakdown;

    [ObservableProperty]
    private bool _isInspectorVisible = true;

    [ObservableProperty]
    private bool _isSidebarVisible = true;

    /// <summary>Show mode's GO-by-type filter, as the raw id string Swift keeps
    /// in scene storage; resolved through <c>CueListGoFilter</c>.</summary>
    [ObservableProperty]
    private string _showGoTypeIdRaw = string.Empty;

    public string DisplayName => FilePath is null ? L.T("Untitled") : Path.GetFileName(FilePath);

    public string WindowTitle => (IsDirty ? "• " : string.Empty) + DisplayName + " — OnlyCue";

    public string Subtitle => L.F("%@ Mode", L.T(EditorMode.Title()));

    public bool IsShowMode => EditorMode == EditorModeKind.Show;

    public bool IsCueMode => EditorMode == EditorModeKind.Cue;

    public bool IsLyricMode => EditorMode == EditorModeKind.Lyric;

    public bool CanCreateCue => EditorMode.AllowsCueCreation(HasActiveItem);

    /// <summary>The resolved GO-by-type filter; <c>null</c> = every type. Only
    /// ever non-null in Show mode.</summary>
    public Guid? ShowGoTypeId =>
        Core.Presentation.CueListGoFilter.Resolve(ShowGoTypeIdRaw, Model.CuePointTypes, IsShowMode);

    /// <summary>Raised when the view should present a sheet the VM cannot open
    /// itself (export, MA2 push, type management, …).</summary>
    public event EventHandler<SheetRequest>? SheetRequested;

    public void RequestSheet(SheetKind kind, object? argument = null)
    {
        if (kind == SheetKind.EditMedia && IsShowMode)
        {
            return; // the media list is read-only during a show (#912)
        }

        SheetRequested?.Invoke(this, new SheetRequest(kind, argument));
    }

    partial void OnEditorModeChanged(EditorModeKind value)
    {
        RefreshAll();
    }

    partial void OnShowGoTypeIdRawChanged(string value) => RefreshAll();

    // MARK: - Undo / dirty

    [RelayCommand]
    private void UndoAction()
    {
        if (Undo.CanUndo)
        {
            Undo.Undo();
        }
    }

    [RelayCommand]
    private void RedoAction()
    {
        if (Undo.CanRedo)
        {
            Undo.Redo();
        }
    }

    public IRelayCommand UndoCommand => UndoActionCommand;

    public IRelayCommand RedoCommand => RedoActionCommand;

    public string UndoMenuTitle => Undo.CanUndo ? L.F("Undo %@", L.T(Undo.UndoActionName)) : L.T("Undo");

    public string RedoMenuTitle => Undo.CanRedo ? L.F("Redo %@", L.T(Undo.RedoActionName)) : L.T("Redo");

    private void OnUndoChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(UndoMenuTitle));
        OnPropertyChanged(nameof(RedoMenuTitle));
    }


    private void OnUndoStep(object? sender, UndoStepKind kind)
    {
        _changeCount = kind switch
        {
            UndoStepKind.Done => _changeCount < 0 ? int.MinValue / 2 : _changeCount + 1,
            UndoStepKind.Redone => _changeCount + 1,
            UndoStepKind.Undone => _changeCount - 1,
            _ => _changeCount
        };
        IsDirty = _changeCount != 0;
    }

    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        Services.Dispatcher.Post(() =>
        {

            RefreshAll();
            if (Model.ActiveItemId != _loadedItemId)
            {
                CueList.ClearSelection();
                _ = ReloadActiveAsync();
            }
            else
            {
                Timecode.OnDocumentChanged();
                OnTimecodeTrackChanged(); // e.g. the source-audio toggle changes the excluded channel
            }
        });
    }

    /// <summary>Re-derives every child view model from the model.</summary>
    public void RefreshAll()
    {
        MediaLibrary.Refresh();
        CueList.Refresh();
        Waveform.RefreshMarkers();
        Lyrics.Refresh();
        Transport.Refresh();
        OnPropertyChanged(nameof(HasActiveItem));
        OnPropertyChanged(nameof(CanCreateCue));
        OnPropertyChanged(nameof(ActiveItem));
        OnPropertyChanged(nameof(ShowGoTypeId));
        RaiseBreakdownChanged();
    }

    // MARK: - Save / close

    [RelayCommand]
    private Task<bool> Save() => SaveAsync();

    [RelayCommand]
    private Task<bool> SaveAs() => SaveAsAsync();

    public async Task<bool> SaveAsync()
    {
        if (FilePath is null)
        {
            return await SaveAsAsync();
        }

        return WriteTo(FilePath);
    }

    public async Task<bool> SaveAsAsync()
    {
        var suggested = FilePath is null ? L.T("Untitled") + ".cuelist" : Path.GetFileName(FilePath);
        var path = await Services.Dialogs.PickSaveFileAsync(L.T("Save"), suggested, [CuelistFilter]);
        if (path is null)
        {
            return false;
        }

        if (!path.EndsWith(".cuelist", StringComparison.OrdinalIgnoreCase))
        {
            path += ".cuelist";
        }

        return WriteTo(path);
    }

    private bool WriteTo(string path)
    {
        try
        {
            var bytes = CueListDocument.EncodeModel(Document.Model);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            FilePath = path;
            _changeCount = 0;
            IsDirty = false;
            Saved?.Invoke(this, path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _ = Services.Dialogs.AlertAsync(L.T("The document could not be saved."), exception.Message);
            return false;
        }
    }

    /// <summary>Raised after a successful save with the file path (feeds the
    /// recent-documents list).</summary>
    public event EventHandler<string>? Saved;

    /// <summary>Asks to save unsaved changes. Returns whether the window may close.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!IsDirty)
        {
            return true;
        }

        return await Services.Dialogs.AskSaveChangesAsync(DisplayName) switch
        {
            SaveChangesChoice.Save => await SaveAsync(),
            SaveChangesChoice.DontSave => true,
            _ => false
        };
    }

    private bool _isDisposed;

    public void Dispose()
    {
        _isDisposed = true;
        _ticker.Dispose();
        Timecode.Stop();
        _waveformCancellation?.Cancel();
        _loadCancellation?.Cancel();
        Document.Changed -= OnDocumentChanged;
        Undo.Changed -= OnUndoChanged;
        Services.Engine.StateChanged -= OnEngineStateChanged;
        Services.Engine.MediaEnded -= OnEngineMediaEnded;
        Services.Engine.Dispose();
    }

    // MARK: - Media loading

    /// <summary>Loads the active item's media into the engine and decodes its
    /// waveform. Mirrors Swift <c>DocumentView.reloadActive()</c>; a missing
    /// file offers relink.</summary>
    public async Task ReloadActiveAsync(bool playWhenLoaded = false, double position = 0)
    {
        _loadCancellation?.Cancel();
        var cancellation = _loadCancellation = new CancellationTokenSource();
        IsStartingSong = false;
        var item = ActiveItem;
        _loadedItemId = item?.Id;

        // Whatever the outcome below, the previous clip'"'"'s waveform and timecode
        // no longer apply: forget its path and re-run detection for this item.
        _waveformPath = null;
        _waveformCancellation?.Cancel();
        _ = Timecode.RunAsync();
        if (item is null)
        {
            Engine.Unload();
            _loadedPath = null;
            Waveform.Data = null;
            Transport.Refresh();
            return;
        }

        var path = Services.PathResolver.Resolve(item, DocumentDirectory);
        if (path is null)
        {
            Engine.Unload();
            _loadedPath = null;
            Waveform.Data = null;
            await OfferRelinkAsync(item);
            return;
        }

        try
        {
            var options = new MediaPlaybackOptions(item.Id, MutedChannelFor(item));
            IsStartingSong = playWhenLoaded;
            try
            {
                _loadedPath = path;
                var opening = Engine.LoadAsync(path, item.Media.Kind, options, cancellation.Token);
                _openings.RemoveAll(other => other.Task.IsCompleted);
                _openings.Add((path, opening));
                await opening;
            }
            finally
            {
                // A load that a newer one replaced has no say any more.
                if (!cancellation.IsCancellationRequested)
                {
                    IsStartingSong = false;
                }
            }

            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            if (position > 0)
            {
                await SeekAsync(position);
                if (cancellation.IsCancellationRequested)
                {
                    return;
                }
            }

            Transport.Refresh();
            if (playWhenLoaded)
            {
                Engine.Play();
            }

            // Detection started above, so a fast (cached or remembered) answer already
            // shapes the first waveform; a slower one reloads it via TrackChanged.
            _waveformPath = path;
            await LoadWaveformAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            await Services.Dialogs.AlertAsync(L.T("Unsupported file"), exception.Message);
        }
    }

    /// <summary>The file that the player has open or is opening.</summary>
    private string? _loadedPath;

    /// <summary>The files being opened. Choosing another song does not stop that: the file is closed
    /// only after it.</summary>
    private readonly List<(string Path, Task Task)> _openings = [];

    public bool HasMediaOpenIn(string folder) => _loadedPath is { } path && ExportFolder.PathInside(folder, path) is not null;

    /// <summary>Ends when a file in <paramref name="folder"/> has been opened, or is null when none is
    /// being opened.</summary>
    public Task? OpeningIn(string folder) => _openings
        .FirstOrDefault(opening => !opening.Task.IsCompleted && ExportFolder.PathInside(folder, opening.Path) is not null).Task;

    /// <summary>Lets go of the open media file, so that its folder can be moved. Returns what loads
    /// it again, paused at the same position, unless another song was chosen or the project closed
    /// meanwhile.</summary>
    public Func<Task> ReleaseMedia()
    {
        var position = Engine.CurrentTime;
        var released = _loadCancellation;
        released?.Cancel();
        _waveformCancellation?.Cancel();
        Timecode.CancelRun();
        Engine.Unload();
        _loadedPath = null;
        IsStartingSong = false;
        return () => _isDisposed || _loadCancellation != released ? Task.CompletedTask : ReloadActiveAsync(position: position);
    }

    /// <summary>Whether the next song is on its way: chosen, but not playing yet.
    /// Nothing plays in that gap, though the show goes on (#941).</summary>
    public bool IsStartingSong { get; private set; }

    private string? _waveformPath;
    private int? _waveformExcluded;
    private CancellationTokenSource? _waveformCancellation;

    /// <summary>Decodes the active clip's waveform without its LTC channel when it
    /// plays music only (v0.20, v0.22). Streams partial results as it goes.</summary>
    private async Task LoadWaveformAsync(CancellationToken loadToken)
    {
        if (_waveformPath is not { } path)
        {
            return;
        }

        _waveformCancellation?.Cancel();
        var cancellation = _waveformCancellation = CancellationTokenSource.CreateLinkedTokenSource(loadToken);
        var excluded = _waveformExcluded = Timecode.ExcludedChannel;
        var progress = new Progress<WaveformData>(partial =>
        {
            if (!cancellation.IsCancellationRequested)
            {
                Waveform.Data = partial;
            }
        });
        try
        {
            var data = await Services.Waveforms.LoadAsync(path, excluded, progress, cancellation.Token);
            if (!cancellation.IsCancellationRequested)
            {
                Waveform.Data = data;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // A failed music-only re-decode keeps whatever waveform was drawn.
        }
    }

    private void OnTimecodeTrackChanged()
    {
        if (_waveformPath is not null && _loadedItemId == Model.ActiveItemId
            && Timecode.ExcludedChannel != _waveformExcluded && _loadCancellation is { } load)
        {
            _ = LoadWaveformAsync(load.Token);
        }

        MediaLibrary.Refresh();
    }

    /// <summary>The channel muted for music-only playback: a striped item that
    /// does not play its original source audio mutes its remembered LTC
    /// channel (schema v19/v20).</summary>
    private static int? MutedChannelFor(MediaItem item) =>
        !item.PlaysOriginalSourceAudio && !item.LtcChannelSelection.DeniesLtc && item.RememberedLtc is { } track
            ? track.LtcChannel
            : null;

    private async Task OfferRelinkAsync(MediaItem item)
    {
        var relink = await Services.Dialogs.ConfirmAsync(
            L.T("Missing media"),
            L.F("%@ couldn't be opened from its saved location.", item.Media.DisplayName),
            L.T("Relink media…"),
            L.T("Continue without media"));
        if (relink)
        {
            await MediaLibrary.RelinkAsync(item.Id);
        }
    }

    // MARK: - Engine events

    private void OnEngineStateChanged(object? sender, EventArgs e) =>
        Services.Dispatcher.Post(() => Transport.Refresh());

    private void OnEngineMediaEnded(object? sender, EventArgs e) =>
        Services.Dispatcher.Post(() => _ = HandleMediaEndedAsync());
}

public enum SheetKind
{
    ExportCues,
    ExportBundle,
    ExportPotPlayer,
    SendToMa2,
    BatchSendToMa2,
    ExportMa2Plugin,
    ManageTypes,
    TimecodeSettings,
    NotesOverlayAppearance,
    OscMonitor,
    MidiMonitor,
    EditMedia,
    CueNotes,
    CueType,
    CueTempo,
    RenumberCues,
    SaveTemplate,
    LoadTemplate,
    ShortcutReference
}

public sealed record SheetRequest(SheetKind Kind, object? Argument);
