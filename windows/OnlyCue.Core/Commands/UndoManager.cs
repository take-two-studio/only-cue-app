namespace OnlyCue.Core.Commands;

/// <summary>
/// The subset of Foundation's <c>UndoManager</c> (as configured by OnlyCue:
/// <c>groupsByEvent = false</c>) that the <c>CueCommands</c> family depends on.
/// Commands register a closure that restores the prior state; a closure that
/// runs during <see cref="Undo"/> registers its own inverse, which becomes the
/// redo step — the same re-entrant pattern Swift's <c>restoreCues</c> uses.
/// </summary>
/// <remarks>
/// Not thread-safe: like its Foundation counterpart it belongs to the UI thread.
/// </remarks>
public sealed class UndoManager
{
    private sealed class Group
    {
        public List<Action> Actions { get; } = [];

        public string Name { get; set; } = string.Empty;
    }

    private readonly List<Group> _undoStack = [];
    private readonly List<Group> _redoStack = [];
    private Group? _openGroup;
    private int _groupingLevel;

    /// <summary>Raised whenever a step is added, undone, redone or cleared.</summary>
    public event EventHandler? Changed;

    /// <summary>Which kind of step just happened — the input to an NSDocument-style
    /// change count (+1 done or redone, −1 undone).</summary>
    public event EventHandler<UndoStepKind>? StepChanged;

    /// <summary>Maximum number of undo steps kept; 0 means unlimited.</summary>
    public int LevelsOfUndo { get; set; }

    public bool IsUndoing { get; private set; }

    public bool IsRedoing { get; private set; }

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public string UndoActionName => _undoStack.Count > 0 ? _undoStack[^1].Name : string.Empty;

    public string RedoActionName => _redoStack.Count > 0 ? _redoStack[^1].Name : string.Empty;

    public int GroupingLevel => _groupingLevel;

    public void BeginUndoGrouping()
    {
        if (_groupingLevel == 0)
        {
            _openGroup = new Group();
        }

        _groupingLevel++;
    }

    public void EndUndoGrouping()
    {
        if (_groupingLevel == 0)
        {
            throw new InvalidOperationException("EndUndoGrouping called without a matching BeginUndoGrouping.");
        }

        _groupingLevel--;
        if (_groupingLevel > 0)
        {
            return;
        }

        var group = _openGroup!;
        _openGroup = null;
        if (group.Actions.Count > 0)
        {
            Commit(group);
        }
    }

    /// <summary>Registers an action that reverses a change. Outside an open
    /// group it forms a step of its own.</summary>
    public void RegisterUndo(Action undo)
    {
        ArgumentNullException.ThrowIfNull(undo);
        if (_openGroup is { } group)
        {
            group.Actions.Add(undo);
            return;
        }

        var single = new Group();
        single.Actions.Add(undo);
        Commit(single);
    }

    /// <summary>Names the open group, or failing that the step most recently
    /// committed to whichever stack is being written.</summary>
    public void SetActionName(string name)
    {
        if (_openGroup is { } group)
        {
            group.Name = name;
            return;
        }

        var target = IsUndoing ? _redoStack : _undoStack;
        if (target.Count > 0)
        {
            target[^1].Name = name;
        }
    }

    public void Undo()
    {
        if (_groupingLevel > 0)
        {
            throw new InvalidOperationException("Undo called with an open undo group.");
        }

        if (_undoStack.Count == 0)
        {
            return;
        }

        var group = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        IsUndoing = true;
        try
        {
            Replay(group);
        }
        finally
        {
            IsUndoing = false;
        }

        OnChanged();
        StepChanged?.Invoke(this, UndoStepKind.Undone);
    }

    public void Redo()
    {
        if (_groupingLevel > 0)
        {
            throw new InvalidOperationException("Redo called with an open undo group.");
        }

        if (_redoStack.Count == 0)
        {
            return;
        }

        var group = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        IsRedoing = true;
        try
        {
            Replay(group);
        }
        finally
        {
            IsRedoing = false;
        }

        OnChanged();
        StepChanged?.Invoke(this, UndoStepKind.Redone);
    }

    public void RemoveAllActions()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _openGroup = null;
        _groupingLevel = 0;
        OnChanged();
        StepChanged?.Invoke(this, UndoStepKind.Cleared);
    }

    /// <summary>Runs a step's actions newest-first inside one group, so every
    /// inverse they register lands as a single step on the opposite stack.</summary>
    private void Replay(Group group)
    {
        BeginUndoGrouping();
        _openGroup!.Name = group.Name;
        for (var index = group.Actions.Count - 1; index >= 0; index--)
        {
            group.Actions[index]();
        }

        EndUndoGrouping();
    }

    private void Commit(Group group)
    {
        if (IsUndoing)
        {
            _redoStack.Add(group);
        }
        else
        {
            if (!IsRedoing)
            {
                _redoStack.Clear();
            }

            _undoStack.Add(group);
            if (LevelsOfUndo > 0 && _undoStack.Count > LevelsOfUndo)
            {
                _undoStack.RemoveAt(0);
            }

            if (!IsRedoing)
            {
                OnChanged();
                StepChanged?.Invoke(this, UndoStepKind.Done);
                return;
            }
        }

        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

public enum UndoStepKind
{
    Done,
    Undone,
    Redone,
    Cleared
}
