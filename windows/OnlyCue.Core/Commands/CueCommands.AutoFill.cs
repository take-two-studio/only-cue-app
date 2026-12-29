using OnlyCue.Core.Document;
using OnlyCue.Core.Planning;

namespace OnlyCue.Core.Commands;

/// <summary>Cue-number auto-fill. Mirrors Swift <c>OnlyCue/Commands/CueCommands+AutoFill.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>
    /// Fills one item's missing cue numbers (#763) with <see cref="CueNumberAutoFill"/>,
    /// as one undo step. Item-targeted rather than active-item so a batch MA2
    /// push (#765) can number any selected song. No-op — no undo step — when
    /// every cue already has a number.
    /// </summary>
    public static void AutoFillCueNumbers(Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is { } item)
        {
            FillCueNumbers(CueNumberAutoFill.Assignments(item.Cues), itemId, document, undoManager);
        }
    }

    /// <summary>The same with numbers that were worked out earlier, so that the document gets
    /// exactly what was sent to the console (#917).</summary>
    public static void FillCueNumbers(
        IReadOnlyDictionary<Guid, double> assignments, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (assignments.Count == 0 || FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var filled = item.Cues.DeepClone();
        foreach (var cue in filled)
        {
            if (assignments.TryGetValue(cue.Id, out var number))
            {
                cue.CueNumber = number;
            }
        }

        SetCues(filled, itemId, document, undoManager);
    }

    /// <summary>Replaces one item's cues, registering the inverse for undo/redo.</summary>
    private static void SetCues(List<Cue> cues, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var before = item.Cues.DeepClone();
        item.Cues = cues;
        Commit(document, undoManager, "Auto-number Cues", () => SetCues(before, itemId, document, undoManager));
    }
}
