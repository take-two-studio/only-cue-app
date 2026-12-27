using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Commands;

/// <summary>
/// The only seam through which anything mutates a <see cref="ProjectModel"/> —
/// undo, future collaboration and AI-suggested cues all hang off it. Mirrors
/// Swift <c>CueCommands</c> (<c>OnlyCue/Commands/CueCommands.swift</c>) and its
/// <c>CueCommands+*.swift</c> extensions, one partial file each.
/// </summary>
/// <remarks>
/// <para>
/// Every Swift <c>static func foo(a:b:document:undoManager:)</c> is
/// <c>Foo(a, b, document, undoManager)</c> here. A <c>null</c> undo manager
/// still mutates, as Swift's <c>undoManager?.</c> chains do.
/// </para>
/// <para>
/// Value semantics by hand: Swift's model is structs, so its
/// <c>let before = …</c> is already a snapshot. Here every snapshot an undo
/// closure captures is a <see cref="ModelClone"/> deep copy, and values a
/// caller passes in are copied before they enter the model, so neither a later
/// edit nor the caller's own object can reach back into the undo history.
/// </para>
/// <para>
/// Every mutation and every undo/redo restore calls
/// <see cref="CueListDocument.NotifyChanged"/> after registering its inverse,
/// so an observer of the document sees the undo state already settled. A no-op
/// (unknown id, unchanged value) neither notifies nor registers.
/// </para>
/// </remarks>
public static partial class CueCommands
{
    // MARK: - Cue mutations (scoped to the active item)

    /// <summary>Adds an unnamed, unnumbered cue of the default (first) type at
    /// <paramref name="time"/> (clamped at 0).</summary>
    public static void AddCueAtPlayhead(double time, CueListDocument document, UndoManager? undoManager)
    {
        if (document.Model.CuePointTypes.Count == 0)
        {
            // Swift asserts: a project with no types violates the model invariant.
            return;
        }

        AppendCue(time, document.Model.CuePointTypes[0].Id, document, undoManager);
    }

    /// <summary>The number-key variant: the caller resolves the type via
    /// <c>CuePointTypeForHotkey</c>. A type id that no longer exists is a no-op,
    /// so a stale id can never mint a cue with no colour.</summary>
    public static void AddCueAtPlayhead(double time, Guid typeId, CueListDocument document, UndoManager? undoManager)
    {
        if (!document.Model.CuePointTypes.Any(type => type.Id == typeId))
        {
            return;
        }

        AppendCue(time, typeId, document, undoManager);
    }

    private static void AppendCue(double time, Guid typeId, CueListDocument document, UndoManager? undoManager)
    {
        var cue = new Cue
        {
            Id = Guid.NewGuid(),
            TypeId = typeId,
            CueNumber = null,
            // #661: cues start unnamed (grandMA2-style).
            Name = string.Empty,
            Time = Math.Max(time, 0),
            Notes = string.Empty,
            FadeTime = FadeTime.Zero
        };
        MutateCues(document, undoManager, "Add Cue", cues => SortedByTime(cues.Append(cue)));
    }

    /// <summary>Deletes every cue in <paramref name="ids"/> as one undo step.</summary>
    public static void Delete(IReadOnlySet<Guid> ids, CueListDocument document, UndoManager? undoManager)
    {
        if (document.Model.ActiveItem?.Cues.Any(cue => ids.Contains(cue.Id)) != true)
        {
            return;
        }

        MutateCues(document, undoManager, "Delete Cue", cues => cues.Where(cue => !ids.Contains(cue.Id)).ToList());
    }

    public static void Rename(Guid cueId, string newName, CueListDocument document, UndoManager? undoManager) =>
        UpdateCue(cueId, document, undoManager, "Rename Cue", cue => cue.Name = newName);

    public static void SetType(Guid cueId, Guid newTypeId, CueListDocument document, UndoManager? undoManager) =>
        UpdateCue(cueId, document, undoManager, "Change Cue Type", cue => cue.TypeId = newTypeId);

    /// <summary>
    /// Sets or clears a cue's number, validated against grandMA2's rules
    /// (<see cref="CueNumberValidator"/>). Mutates only on
    /// <see cref="CueNumberValidationKind.Ok"/>; any other result is returned so
    /// the UI can show the inline error and revert the field.
    /// </summary>
    public static CueNumberValidationResult SetCueNumber(
        Guid cueId,
        double? newNumber,
        CueListDocument document,
        UndoManager? undoManager)
    {
        var cues = document.Model.ActiveItem?.Cues ?? [];
        var result = CueNumberValidator.Validate(newNumber, cueId, cues);
        if (result.Kind != CueNumberValidationKind.Ok)
        {
            return result;
        }

        UpdateCue(cueId, document, undoManager, "Change Cue Number", cue => cue.CueNumber = newNumber);
        return CueNumberValidationResult.Ok;
    }

    public static void SetFadeTime(Guid cueId, FadeTime newFade, CueListDocument document, UndoManager? undoManager)
    {
        var copy = new FadeTime { FadeIn = newFade.FadeIn, FadeOut = newFade.FadeOut };
        UpdateCue(cueId, document, undoManager, "Change Cue Fade", cue => cue.FadeTime = copy);
    }

    public static void SetNotes(Guid cueId, string newNotes, CueListDocument document, UndoManager? undoManager) =>
        UpdateCue(cueId, document, undoManager, "Change Cue Notes", cue => cue.Notes = newNotes);

    /// <summary>
    /// Drops a new cue at <paramref name="time"/> inheriting type, name, notes and
    /// fade from <paramref name="cueId"/>, with a fresh id and no number (the user
    /// numbers it). Silent no-op when the source is not in the active item.
    /// </summary>
    public static void DuplicateAtPlayhead(Guid cueId, double time, CueListDocument document, UndoManager? undoManager)
    {
        var source = document.Model.ActiveItem?.Cues.FirstOrDefault(cue => cue.Id == cueId);
        if (source is null)
        {
            return;
        }

        var cue = new Cue
        {
            Id = Guid.NewGuid(),
            TypeId = source.TypeId,
            CueNumber = null,
            Name = source.Name,
            Time = Math.Max(time, 0),
            Notes = source.Notes,
            FadeTime = new FadeTime { FadeIn = source.FadeTime.FadeIn, FadeOut = source.FadeTime.FadeOut }
        };
        MutateCues(document, undoManager, "Duplicate Cue", cues => SortedByTime(cues.Append(cue)));
    }

    /// <summary>Moves one cue (clamped at 0) and re-sorts. Never touches cue
    /// numbers, even when the move inverts their order.</summary>
    public static void Retime(Guid cueId, double newTime, CueListDocument document, UndoManager? undoManager) =>
        MutateCues(document, undoManager, "Retime Cue", cues =>
        {
            foreach (var cue in cues.Where(cue => cue.Id == cueId))
            {
                cue.Time = Math.Max(newTime, 0);
            }

            return SortedByTime(cues);
        });

    /// <summary>Shifts every cue in <paramref name="ids"/> by <paramref name="delta"/>
    /// seconds (clamped at 0), re-sorted, in one undo step. No-op for an empty set.</summary>
    public static void NudgeCues(IReadOnlySet<Guid> ids, double delta, CueListDocument document, UndoManager? undoManager)
    {
        if (ids.Count == 0)
        {
            return;
        }

        MutateCues(document, undoManager, "Nudge Cues", cues =>
        {
            foreach (var cue in cues.Where(cue => ids.Contains(cue.Id)))
            {
                cue.Time = Math.Max(cue.Time + delta, 0);
            }

            return SortedByTime(cues);
        });
    }

    /// <summary>Moves every cue in <paramref name="ids"/> to <paramref name="time"/>
    /// (clamped at 0), re-sorted, in one undo step — snapping several stacks them.
    /// No-op for an empty set.</summary>
    public static void SnapCues(IReadOnlySet<Guid> ids, double time, CueListDocument document, UndoManager? undoManager)
    {
        if (ids.Count == 0)
        {
            return;
        }

        MutateCues(document, undoManager, "Snap Cues", cues =>
        {
            foreach (var cue in cues.Where(cue => ids.Contains(cue.Id)))
            {
                cue.Time = Math.Max(time, 0);
            }

            return SortedByTime(cues);
        });
    }

    // MARK: - Internals

    private static void UpdateCue(
        Guid cueId,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Action<Cue> update) =>
        MutateCues(document, undoManager, actionName, cues =>
        {
            foreach (var cue in cues.Where(cue => cue.Id == cueId))
            {
                update(cue);
            }

            return cues;
        });

    /// <summary>
    /// Replaces the active item's cues with <paramref name="change"/>'s result in
    /// one undo step. <paramref name="change"/> receives a private deep copy, so
    /// it may edit cues in place. No-op without an active item.
    /// </summary>
    public static void MutateCues(
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Func<List<Cue>, List<Cue>> change)
    {
        if (document.Model.ActiveItemIndex() is not { } index)
        {
            return;
        }

        var item = document.Model.Items[index];
        var before = item.Cues.DeepClone();
        item.Cues = change(item.Cues.DeepClone());
        var itemId = item.Id;
        Commit(document, undoManager, actionName, () => RestoreCues(itemId, before, document, undoManager, actionName));
    }

    private static void RestoreCues(
        Guid itemId,
        List<Cue> oldCues,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var current = item.Cues.DeepClone();
        item.Cues = oldCues;
        Commit(document, undoManager, actionName, () => RestoreCues(itemId, current, document, undoManager, actionName));
    }

    /// <summary>Registers <paramref name="undo"/> as one named step (when there is
    /// an undo manager), then notifies the document's observers.</summary>
    private static void Commit(CueListDocument document, UndoManager? undoManager, string actionName, Action undo)
    {
        if (undoManager is not null)
        {
            undoManager.BeginUndoGrouping();
            try
            {
                undoManager.RegisterUndo(undo);
                undoManager.SetActionName(actionName);
            }
            finally
            {
                undoManager.EndUndoGrouping();
            }
        }

        document.NotifyChanged();
    }

    /// <summary>Stable time sort — Swift's <c>sorted { $0.time &lt; $1.time }</c>
    /// keeps equal-time cues in their existing order in practice, and so does
    /// <c>OrderBy</c>.</summary>
    private static List<Cue> SortedByTime(IEnumerable<Cue> cues) => cues.OrderBy(cue => cue.Time).ToList();

    private static MediaItem? FindItem(CueListDocument document, Guid itemId) =>
        document.Model.Items.FirstOrDefault(item => item.Id == itemId);
}
