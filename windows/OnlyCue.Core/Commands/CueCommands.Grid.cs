using OnlyCue.Core.Document;
using OnlyCue.Core.Tempo;

namespace OnlyCue.Core.Commands;

/// <summary>The resolution grid snapping works at. Mirrors Swift
/// <c>CueCommands.GridResolution</c>.</summary>
public enum GridResolution
{
    Beat,
    Bar
}

/// <summary>Tempo-grid snapping (v11). Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+Grid.swift</c>.</summary>
/// <remarks>
/// Swift overloads <c>snapCues(_:toBeatIn:…)</c> and <c>snapCues(_:toBarIn:…)</c>
/// on the argument label alone, which C# cannot; the two become
/// <see cref="SnapCuesToBeat"/> / <see cref="SnapCuesToBar"/>, plus a
/// <see cref="GridResolution"/>-taking <see cref="SnapCues(IReadOnlySet{Guid}, DerivedTempoGrid, GridResolution, double, CueListDocument, UndoManager?)"/>.
/// </remarks>
public static partial class CueCommands
{
    /// <summary>Moves every selected cue to the nearest beat of <paramref name="grid"/>
    /// (clamped at 0), re-sorted, in one undo step. No-op for an empty selection
    /// or an empty grid.</summary>
    public static void SnapCuesToBeat(
        IReadOnlySet<Guid> ids,
        DerivedTempoGrid grid,
        double itemDuration,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (ids.Count == 0 || grid.IsEmpty)
        {
            return;
        }

        MutateCues(document, undoManager, "Snap Cues to Beat",
            cues => Snapping(cues, ids, time => grid.NearestBeat(time, itemDuration)));
    }

    /// <summary>Moves every selected cue to the nearest bar line (downbeat).</summary>
    public static void SnapCuesToBar(
        IReadOnlySet<Guid> ids,
        DerivedTempoGrid grid,
        double itemDuration,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (ids.Count == 0 || grid.IsEmpty)
        {
            return;
        }

        MutateCues(document, undoManager, "Snap Cues to Bar",
            cues => Snapping(cues, ids, time => grid.NearestBar(time, itemDuration)));
    }

    public static void SnapCues(
        IReadOnlySet<Guid> ids,
        DerivedTempoGrid grid,
        GridResolution resolution,
        double itemDuration,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (resolution == GridResolution.Bar)
        {
            SnapCuesToBar(ids, grid, itemDuration, document, undoManager);
        }
        else
        {
            SnapCuesToBeat(ids, grid, itemDuration, document, undoManager);
        }
    }

    private static List<Cue> Snapping(List<Cue> cues, IReadOnlySet<Guid> ids, Func<double, double?> nearest)
    {
        foreach (var cue in cues.Where(cue => ids.Contains(cue.Id)))
        {
            if (nearest(cue.Time) is { } target)
            {
                cue.Time = Math.Max(target, 0);
            }
        }

        return SortedByTime(cues);
    }
}
