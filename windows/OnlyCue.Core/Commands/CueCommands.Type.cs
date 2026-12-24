using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Bulk retype. Mirrors Swift <c>OnlyCue/Commands/CueCommands+Type.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>Changes the type of every cue in <paramref name="ids"/> (#752) —
    /// only the type id changes — in one undo step. No-op for an empty set.</summary>
    public static void SetTypeForSelected(IReadOnlySet<Guid> ids, Guid newTypeId, CueListDocument document, UndoManager? undoManager)
    {
        if (ids.Count == 0)
        {
            return;
        }

        MutateCues(document, undoManager, "Change Cue Type", cues =>
        {
            foreach (var cue in cues.Where(cue => ids.Contains(cue.Id)))
            {
                cue.TypeId = newTypeId;
            }

            return cues;
        });
    }
}
