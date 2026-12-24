using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>grandMA2 push target persistence. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+MA2.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>Persists the push target on an item (#683) so the next push
    /// pre-fills the same slots. Unknown ids are no-ops; setting the current
    /// value again registers no undo.</summary>
    public static void SetMa2PushTarget(Ma2PushTarget? target, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.Ma2PushTarget?.DeepClone();
        if (previous.ValueEquals(target))
        {
            return;
        }

        item.Ma2PushTarget = target?.DeepClone();
        Commit(document, undoManager, "Set grandMA2 Target",
            () => SetMa2PushTarget(previous, itemId, document, undoManager));
    }
}
