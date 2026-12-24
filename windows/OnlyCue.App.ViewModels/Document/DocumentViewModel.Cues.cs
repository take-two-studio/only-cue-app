using CommunityToolkit.Mvvm.Input;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Tempo;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>Cue creation and selected-cue editing. Mirrors
/// <c>DocumentView+Transport.addCueAtPlayhead</c>, <c>triggerHotkey</c> and the
/// <c>CueListPane</c> selected-cue handlers.</summary>
public sealed partial class DocumentViewModel
{
    /// <summary>One frame at 30 fps — the multi-select nudge step.</summary>
    public const double NudgeStep = 1.0 / 30.0;

    [RelayCommand]
    private void AddCueAtPlayhead()
    {
        if (!CanCreateCue)
        {
            return;
        }

        CueCommands.AddCueAtPlayhead(Engine.CurrentTime, Document, Undo);
    }

    /// <summary>Digit hotkey: add a cue of the type bound to
    /// <paramref name="digit"/>, if any (#592: never in Show mode).</summary>
    public void AddCueOfType(int digit)
    {
        if (!CanCreateCue)
        {
            return;
        }

        var type = Model.CuePointTypeForHotkey(digit);
        if (type is null)
        {
            return;
        }

        CueCommands.AddCueAtPlayhead(Engine.CurrentTime, type.Id, Document, Undo);
    }

    [RelayCommand]
    private void DeleteSelectedCues()
    {
        if (IsShowMode || CueList.SelectedIds.Count == 0)
        {
            return;
        }

        Undo.BeginUndoGrouping();
        foreach (var id in CueList.SelectedIds.ToList())
        {
            CueCommands.Delete(id, Document, Undo);
        }

        Undo.EndUndoGrouping();
        CueList.ClearSelection();
    }

    [RelayCommand]
    private void DuplicateCueAtPlayhead()
    {
        if (IsShowMode || CueList.SoleSelectedId is not { } id)
        {
            return;
        }

        CueCommands.DuplicateAtPlayhead(id, Engine.CurrentTime, Document, Undo);
    }

    [RelayCommand]
    private void NudgeSelectedBack() => Nudge(-NudgeStep);

    [RelayCommand]
    private void NudgeSelectedForward() => Nudge(NudgeStep);

    private void Nudge(double delta)
    {
        if (IsShowMode)
        {
            return;
        }

        CueCommands.NudgeCues(CueList.SelectedIds.ToHashSet(), delta, Document, Undo);
    }

    [RelayCommand]
    private void SnapSelectedToPlayhead()
    {
        if (IsShowMode)
        {
            return;
        }

        CueCommands.SnapCues(CueList.SelectedIds.ToHashSet(), Engine.CurrentTime, Document, Undo);
    }

    [RelayCommand]
    private void SnapSelectedToBeat() => SnapToGrid(bar: false);

    [RelayCommand]
    private void SnapSelectedToBar() => SnapToGrid(bar: true);

    private void SnapToGrid(bool bar)
    {
        if (IsShowMode || ActiveItem is not { } item)
        {
            return;
        }

        var grid = DerivedTempoGrid.From(item.Cues);
        var ids = CueList.SelectedIds.ToHashSet();
        if (bar)
        {
            CueCommands.SnapCuesToBar(ids, grid, item.Media.Duration, Document, Undo);
        }
        else
        {
            CueCommands.SnapCuesToBeat(ids, grid, item.Media.Duration, Document, Undo);
        }
    }

    [RelayCommand]
    private void AutoFillCueNumbers()
    {
        if (!IsShowMode)
        {
            if (Model.ActiveItemId is { } itemId)
            {
                CueCommands.AutoFillCueNumbers(itemId, Document, Undo);
            }
        }
    }

    /// <summary>Seeks to a cue (the row's colour stripe, a marker click).</summary>
    public Task SeekToCueAsync(Guid cueId)
    {
        var cue = ActiveItem?.Cues.FirstOrDefault(candidate => candidate.Id == cueId);
        return cue is null ? Task.CompletedTask : SeekAsync(cue.Time);
    }

    /// <summary>Retimes a cue from a marker drag (Cue mode only).</summary>
    public void RetimeCue(Guid cueId, double time)
    {
        if (!EditorMode.CueMarkersEditable())
        {
            return;
        }

        CueCommands.Retime(cueId, time, Document, Undo);
    }
}
