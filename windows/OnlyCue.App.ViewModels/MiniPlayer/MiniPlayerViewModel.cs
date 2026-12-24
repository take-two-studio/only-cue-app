using System.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.MiniPlayer;

/// <summary>
/// The Mini Player's state and actions for the document it follows (P11–P13).
/// Mirrors Swift <c>MiniPlayerHostView</c> (model derivation and button
/// wiring), <c>MiniPlaybackActions</c> (one action seam for buttons and keys)
/// and <c>DocumentView+MiniKeyMonitor</c> (the playback-key allowlist). Every
/// action goes through the <see cref="DocumentViewModel"/>'s own transport
/// handlers, so the Mini Player and the main window cannot drift.
/// </summary>
public sealed class MiniPlayerViewModel(KeymapStore keymap) : IDisposable
{
    private static readonly MiniPlayerModel EmptyModel = MiniPlayerModel.Make(
        0, 0, null, new ProjectTimecodeSettings(), [], EditorMode.Cue);

    private Snapshot _state = new(EmptyModel, false, false, false, false, false);

    /// <summary>Raised when anything the Mini Player shows changed — at most
    /// once per document tick, and only when the readouts actually moved.</summary>
    public event EventHandler? Changed;

    /// <summary>The document the Mini Player follows; <c>null</c> when detached.</summary>
    public DocumentViewModel? Document { get; private set; }

    public MiniPlayerModel Model => _state.Model;

    public bool IsEmpty => Model.IsEmpty;

    public string MediaName => Model.MediaName;

    /// <summary>The SMPTE readout at the playhead.</summary>
    public string Clock => Model.Timecode;

    public string FramerateLabel => Model.FramerateLabel;

    /// <summary>Playhead position as a 0…1 fraction of the clip.</summary>
    public double Progress => Model.Progress;

    /// <summary>The clip length (<c>mm:ss</c>) at the bar's trailing end.</summary>
    public string LengthText => Model.LengthLabel;

    public IReadOnlyList<MiniPlayerCueMarker> Markers => Model.CueMarkers;

    public MiniPlayerCueDisplay? CurrentCue => Model.CurrentCue;

    public MiniPlayerNextCue? NextCue => Model.NextCue;

    /// <summary>Show mode: the GO button is shown.</summary>
    public bool IsShowMode => Model.ShowsGo;

    public bool IsPlaying => _state.IsPlaying;

    public bool CanPreviousSong => _state.CanPreviousSong;

    public bool CanNextSong => _state.CanNextSong;

    public bool CanPreviousCue => _state.CanPreviousCue;

    public bool CanNextCue => _state.CanNextCue;

    public void Attach(DocumentViewModel? document)
    {
        if (ReferenceEquals(document, Document))
        {
            Refresh();
            return;
        }

        if (Document is not null)
        {
            Document.TimeTick -= OnTick;
            Document.PropertyChanged -= OnDocumentPropertyChanged;
            Document.Document.Changed -= OnModelChanged;
        }

        Document = document;
        if (Document is not null)
        {
            Document.TimeTick += OnTick;
            Document.PropertyChanged += OnDocumentPropertyChanged;
            Document.Document.Changed += OnModelChanged;
        }

        Refresh();
    }

    public void Dispose() => Attach(null);

    // MARK: - Actions (buttons and keys share them)

    public void PlayPause()
    {
        Document?.PlayPauseCommand.Execute(null);
        Refresh();
    }

    public Task PreviousCueAsync() => RunAsync(document => document.StepCueAsync(forward: false));

    public Task NextCueAsync() => RunAsync(document => document.StepCueAsync(forward: true));

    /// <summary>Switches to the previous item and plays it (#753).</summary>
    public Task PreviousSongAsync() => RunAsync(document => document.StepSongAsync(forward: false));

    /// <summary>Switches to the next item and plays it (#753).</summary>
    public Task NextSongAsync() => RunAsync(document => document.StepSongAsync(forward: true));

    /// <summary>GO: seek to the next cue (of the Show filter) and play. Not
    /// mode-gated, as the Mini Player's GO is not on macOS.</summary>
    public Task GoAsync() => RunAsync(document => document.GoAsync());

    /// <summary>The progress bar's scrub: an absolute seek to a 0…1 fraction
    /// of the clip (#758); a no-op while empty or the length is unknown.</summary>
    public void SeekToFraction(double fraction)
    {
        if (Document is not { } document || IsEmpty
            || MiniPlaybackActions.SeekTarget(fraction, document.Engine.Duration) is not { } target)
        {
            return;
        }

        _ = RunAsync(_ => document.SeekAsync(target));
    }

    /// <summary>
    /// Handles a key-down while the Mini Player is the active window (#743).
    /// Only the playback allowlist (<see cref="MiniPlaybackKeymap"/>) is taken,
    /// with the user's live bindings; editing keys (add cue, digits, snap…)
    /// are refused. Returns whether the key was handled.
    /// </summary>
    public bool HandleKey(KeyChord chord)
    {
        if (Document is null || MiniPlaybackKeymap.Action(chord, keymap.Keymap) is not { } action)
        {
            return false;
        }

        _ = PerformAsync(action);
        return true;
    }

    public Task PerformAsync(MiniPlaybackAction action)
    {
        switch (action)
        {
            case MiniPlaybackAction.PlayPause:
                PlayPause();
                return Task.CompletedTask;
            case MiniPlaybackAction.JumpBack:
                return RunAsync(document => document.JumpAsync(-1));
            case MiniPlaybackAction.JumpForward:
                return RunAsync(document => document.JumpAsync(1));
            case MiniPlaybackAction.StepPrevCue:
                return PreviousCueAsync();
            case MiniPlaybackAction.StepNextCue:
                return NextCueAsync();
            case MiniPlaybackAction.Go:
                return GoAsync();
            case MiniPlaybackAction.RateUp:
                return Run(document => document.RateUpCommand.Execute(null));
            case MiniPlaybackAction.RateDown:
                return Run(document => document.RateDownCommand.Execute(null));
            case MiniPlaybackAction.RateReset:
                return Run(document => document.RateResetCommand.Execute(null));
            default:
                return Task.CompletedTask;
        }
    }

    private Task Run(Action<DocumentViewModel> action)
    {
        if (Document is { } document)
        {
            action(document);
            Refresh();
        }

        return Task.CompletedTask;
    }

    private async Task RunAsync(Func<DocumentViewModel, Task> action)
    {
        if (Document is not { } document)
        {
            return;
        }

        await action(document);
        Refresh();
    }

    // MARK: - State

    private void OnTick(object? sender, double time) => Refresh();

    private void OnModelChanged(object? sender, EventArgs e) => Refresh();

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentViewModel.EditorMode) or nameof(DocumentViewModel.ShowGoTypeIdRaw)
            or nameof(DocumentViewModel.ActiveItem))
        {
            Refresh();
        }
    }

    /// <summary>Re-derives the state; raises <see cref="Changed"/> when it moved.</summary>
    public void Refresh()
    {
        var next = Derive(Document);
        if (next == _state)
        {
            return;
        }

        _state = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Snapshot Derive(DocumentViewModel? document)
    {
        if (document is null)
        {
            return new Snapshot(EmptyModel, false, false, false, false, false);
        }

        var engine = document.Engine;
        var model = document.Model;
        var item = model.ActiveItem;
        var typeId = document.ShowGoTypeId;
        var now = engine.CurrentTime;
        var mode = document.EditorMode switch
        {
            EditorModeKind.Show => EditorMode.Show,
            EditorModeKind.Lyric => EditorMode.Lyric,
            _ => EditorMode.Cue
        };

        return new Snapshot(
            MiniPlayerModel.Make(now, engine.Duration, item, model.TimecodeSettings, model.CuePointTypes, mode, typeId),
            item is not null && engine.IsPlaying,
            CueCommands.CanStepSong(PlayheadStep.Previous, model.ActiveItemId, model.Items),
            CueCommands.CanStepSong(PlayheadStep.Next, model.ActiveItemId, model.Items),
            item?.CueSteppingFrom(now, PlayheadStep.Previous, typeId) is not null,
            item?.CueSteppingFrom(now, PlayheadStep.Next, typeId) is not null);
    }

    private sealed record Snapshot(
        MiniPlayerModel Model,
        bool IsPlaying,
        bool CanPreviousSong,
        bool CanNextSong,
        bool CanPreviousCue,
        bool CanNextCue);
}
