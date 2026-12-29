using CommunityToolkit.Mvvm.Input;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>Playback, stepping, GO and end-of-media handling. Mirrors
/// <c>DocumentView+Transport</c>, <c>+ShowGo</c>, <c>+PlaybackMode</c> and
/// <c>+PauseAtEachCue</c>.</summary>
public sealed partial class DocumentViewModel
{
    /// <summary>Raised when the LTC/MTC interlock refuses a transport change
    /// (rate change, loop restart while timecode output runs) so the view can
    /// flash the status pill, as macOS does.</summary>
    public event EventHandler? InterlockEngaged;

    /// <summary>Whether timecode output (LTC or MTC) is running; set by the
    /// output hosts. While true, rate changes and loop/auto-next restarts are
    /// refused (Swift <c>TimecodeOutputInterlock</c>).</summary>
    public bool TimecodeOutputEngaged { get; set; }

    [RelayCommand]
    private void PlayPause()
    {
        if (!Engine.IsLoaded)
        {
            return;
        }

        if (Engine.IsPlaying)
        {
            Engine.Pause();
        }
        else
        {
            Engine.Play();
        }

        Transport.Refresh();
    }

    [RelayCommand]
    private Task JumpBack() => JumpAsync(-1);

    [RelayCommand]
    private Task JumpForward() => JumpAsync(1);

    public Task JumpAsync(double seconds) => SeekAsync(Math.Max(0, Engine.CurrentTime + seconds));

    public async Task SeekAsync(double seconds)
    {
        await Engine.SeekAsync(Math.Max(0, seconds));
        _lastTickTime = Engine.CurrentTime;
        OnTick();
    }

    [RelayCommand]
    private Task StepPreviousCue() => StepCueAsync(forward: false);

    [RelayCommand]
    private Task StepNextCue() => StepCueAsync(forward: true);

    /// <summary>Seeks one cue earlier or later relative to the active cue,
    /// within the GO-by-type filter. Mirrors Swift
    /// <c>MediaItem.cue(steppingFrom:direction:typeID:)</c> (#709).</summary>
    public async Task StepCueAsync(bool forward)
    {
        if (ActiveItem is not { } item)
        {
            return;
        }

        var target = item.CueSteppingFrom(Engine.CurrentTime, forward ? PlayheadStep.Next : PlayheadStep.Previous, ShowGoTypeId);
        if (target is not null)
        {
            await SeekAsync(target.Time);
        }
    }

    [RelayCommand]
    private Task Go() => GoAsync();

    /// <summary>Show-mode GO: seek to the next cue (of the filtered type) and
    /// play. A no-op past the last cue.</summary>
    public async Task GoAsync()
    {
        if (ActiveItem is not { } item)
        {
            return;
        }

        var next = item.CueSteppingFrom(Engine.CurrentTime, PlayheadStep.Next, ShowGoTypeId);
        if (next is null)
        {
            return;
        }

        await SeekAsync(next.Time);
        Engine.Play();
        Transport.Refresh();
    }

    [RelayCommand]
    private async Task Stop()
    {
        Engine.Pause();
        await SeekAsync(0);
        Transport.Refresh();
    }

    [RelayCommand]
    private Task StepPreviousSong() => StepSongAsync(forward: false);

    [RelayCommand]
    private Task StepNextSong() => StepSongAsync(forward: true);

    public async Task StepSongAsync(bool forward)
    {
        if (Model.ActiveItemId is not { } activeId)
        {
            return;
        }

        var targetId = forward
            ? CueCommands.NextMediaItemId(activeId, Model.Items)
            : CueCommands.PreviousMediaItemId(activeId, Model.Items);
        if (targetId is null)
        {
            return;
        }

        await ActivateAndPlayAsync(targetId.Value);
    }

    private async Task ActivateAndPlayAsync(Guid itemId)
    {
        CueCommands.SetActiveItem(itemId, Document);
        CueList.ClearSelection();
        await ReloadActiveAsync(playWhenLoaded: true);
    }

    /// <summary>End-of-media policy. Mirrors Swift
    /// <c>DocumentView.handleMediaDidReachEnd()</c>: Loop and Auto-Next are
    /// refused while timecode output runs, which would otherwise jump.</summary>
    public async Task HandleMediaEndedAsync()
    {
        switch (Model.PlaybackMode)
        {
            case PlaybackMode.Loop:
                if (TimecodeOutputEngaged)
                {
                    InterlockEngaged?.Invoke(this, EventArgs.Empty);
                    return;
                }

                await SeekAsync(0);
                Engine.Play();
                break;
            case PlaybackMode.AutoNext:
                if (TimecodeOutputEngaged)
                {
                    InterlockEngaged?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (Model.ActiveItemId is { } current && CueCommands.NextMediaItemId(current, Model.Items) is { } next)
                {
                    await ActivateAndPlayAsync(next);
                }

                break;
            default:
                break;
        }

        Transport.Refresh();
    }

    public void SetPlaybackMode(PlaybackMode mode) => CueCommands.SetPlaybackMode(mode, Document, Undo);

    // MARK: - Rate (rehearsal aid; never persisted)

    /// <summary>Swift <c>PlayerEngine.playbackRateRange</c>.</summary>
    public const double MinimumRate = 0.1;

    public const double MaximumRate = 3.0;

    [RelayCommand]
    private void RateUp() => ChangeRate(Core.Presentation.PlaybackRateChange.Up);

    [RelayCommand]
    private void RateDown() => ChangeRate(Core.Presentation.PlaybackRateChange.Down);

    [RelayCommand]
    private void RateReset() => ChangeRate(Core.Presentation.PlaybackRateChange.Reset);

    /// <summary>±0.1× steps, refused while timecode output runs (spec §3.5 —
    /// <c>PlaybackRateController</c>).</summary>
    private void ChangeRate(Core.Presentation.PlaybackRateChange change)
    {
        var decision = Core.Presentation.PlaybackRateController.Decide(change, Engine.Rate, TimecodeOutputEngaged);
        if (decision.IsBlocked)
        {
            InterlockEngaged?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Snap to tenths so repeated steps never accumulate float error.
        Engine.Rate = Math.Round(Math.Clamp(decision.ProposedRate, MinimumRate, MaximumRate), 1, MidpointRounding.AwayFromZero);
        Transport.Refresh();
    }

    // MARK: - Tick

    /// <summary>~30 Hz: advances the readouts, playhead and current-cue
    /// highlight, and runs Pause-at-Each-Cue.</summary>
    private void OnTick()
    {
        var now = Engine.CurrentTime;
        var previous = _lastTickTime;
        _lastTickTime = now;

        if (Engine.IsPlaying && ActiveItem is { } item
            && Core.Document.PauseAtEachCue.CueToPauseAt(PauseAtEachCue, Engine.Rate, item.Cues, previous, now) is { } crossed)
        {
            Engine.Pause();
            CueList.SelectOnly(crossed.Id);
        }

        Transport.Tick(now);
        Timecode.Tick(now);
        UpdateOverlay(now);
        Waveform.PlayheadTime = now;
        CueList.UpdateCurrent(now);
        TimeTick?.Invoke(this, now);
    }

    /// <summary>Raised on every tick with the engine time, for overlays and the
    /// mini player.</summary>
    public event EventHandler<double>? TimeTick;

    /// <summary>Forces a tick now (after a seek from the view).</summary>
    public void TickNow() => OnTick();
}

