using OnlyCue.Core.AppModel.Keyboard;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>The one place a <see cref="KeymapAction"/> becomes behaviour —
/// shared by keyboard shortcuts, menu items and MIDI (#699), as the macOS
/// keymap, command menus and <c>MIDICommandDispatcher</c> all funnel into the
/// same handlers.</summary>
public sealed partial class DocumentViewModel
{
    /// <summary>Performs <paramref name="action"/>. Returns whether it applied
    /// (a GO outside Show mode, for instance, does not).</summary>
    public async Task<bool> PerformAsync(KeymapAction action)
    {
        switch (action)
        {
            case KeymapAction.ImportMedia:
                var allowsImport = !IsShowMode;
                await MediaLibrary.ImportAsync();
                return allowsImport;
            case KeymapAction.ExportCues:
                RequestSheet(SheetKind.ExportCues);
                return true;
            case KeymapAction.WaveformZoomIn:
                Waveform.ZoomIn();
                return true;
            case KeymapAction.WaveformZoomOut:
                Waveform.ZoomOut();
                return true;
            case KeymapAction.WaveformZoomReset:
                Waveform.ZoomReset();
                return true;
            case KeymapAction.ToggleNotesOverlay:
                ShowNotesOverlay = !ShowNotesOverlay;
                return true;
            case KeymapAction.ToggleTimelineBreakdown:
                ShowTimelineBreakdown = !ShowTimelineBreakdown;
                return true;
            case KeymapAction.ToggleTempoGrid:
                Waveform.ShowTempoGrid = !Waveform.ShowTempoGrid;
                return true;
            case KeymapAction.TogglePauseAtEachCue:
                PauseAtEachCue = !PauseAtEachCue;
                return true;
            case KeymapAction.SnapSelectedCueToPlayhead:
                SnapSelectedToPlayheadCommand.Execute(null);
                return true;
            case KeymapAction.SnapSelectedCuesToBeat:
                SnapSelectedToBeatCommand.Execute(null);
                return true;
            case KeymapAction.SnapSelectedCuesToBar:
                SnapSelectedToBarCommand.Execute(null);
                return true;
            case KeymapAction.DuplicateCueAtPlayhead:
                DuplicateCueAtPlayheadCommand.Execute(null);
                return true;
            case KeymapAction.NudgeSelectedCueBack:
                NudgeSelectedBackCommand.Execute(null);
                return true;
            case KeymapAction.NudgeSelectedCueForward:
                NudgeSelectedForwardCommand.Execute(null);
                return true;
            case KeymapAction.PlayPause:
                PlayPauseCommand.Execute(null);
                return true;
            case KeymapAction.JumpBack:
                await JumpAsync(-1);
                return true;
            case KeymapAction.JumpForward:
                await JumpAsync(1);
                return true;
            case KeymapAction.StepPrevCue:
                await StepCueAsync(forward: false);
                return true;
            case KeymapAction.StepNextCue:
                await StepCueAsync(forward: true);
                return true;
            case KeymapAction.PlaybackRateUp:
                RateUpCommand.Execute(null);
                return true;
            case KeymapAction.PlaybackRateDown:
                RateDownCommand.Execute(null);
                return true;
            case KeymapAction.PlaybackRateReset:
                RateResetCommand.Execute(null);
                return true;
            case KeymapAction.AddCue:
                AddCueAtPlayheadCommand.Execute(null);
                return CanCreateCue;
            case KeymapAction.Go:
                if (!IsShowMode)
                {
                    return false;
                }

                await GoAsync();
                return true;
            case KeymapAction.Stop:
                await StopCommand.ExecuteAsync(null);
                return true;
            default:
                for (var digit = 0; digit <= 9; digit++)
                {
                    if (KeymapActions.AddCueOfType(digit) == action)
                    {
                        AddCueOfType(digit);
                        return CanCreateCue;
                    }
                }

                return false;
        }
    }
}
