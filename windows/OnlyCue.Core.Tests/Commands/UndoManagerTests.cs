using OnlyCue.Core.Commands;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Pins the subset of <c>NSUndoManager</c> (with <c>groupsByEvent = false</c>)
/// that the Swift <c>CueCommands</c> family relies on, so the ported commands
/// and their ported tests behave the same on both platforms.
/// </summary>
public sealed class UndoManagerTests
{
    [Fact]
    public void FreshManager_CannotUndoOrRedo()
    {
        var undo = new UndoManager();

        Assert.False(undo.CanUndo);
        Assert.False(undo.CanRedo);
        Assert.Equal(string.Empty, undo.UndoActionName);
    }

    [Fact]
    public void RegisterInsideGroup_UndoRunsAction()
    {
        var undo = new UndoManager();
        var value = 1;

        undo.BeginUndoGrouping();
        undo.RegisterUndo(() => value = 0);
        undo.SetActionName("Set Value");
        undo.EndUndoGrouping();

        Assert.True(undo.CanUndo);
        Assert.Equal("Set Value", undo.UndoActionName);
        undo.Undo();
        Assert.Equal(0, value);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RegisterOutsideGroup_FormsItsOwnStep()
    {
        var undo = new UndoManager();
        var log = new List<string>();

        undo.RegisterUndo(() => log.Add("a"));
        undo.RegisterUndo(() => log.Add("b"));

        undo.Undo();
        Assert.Equal(["b"], log);
        undo.Undo();
        Assert.Equal(["b", "a"], log);
    }

    [Fact]
    public void NestedGroups_CollapseIntoOneStep_UndoneInReverseOrder()
    {
        var undo = new UndoManager();
        var log = new List<string>();

        undo.BeginUndoGrouping();
        undo.RegisterUndo(() => log.Add("first"));
        undo.BeginUndoGrouping();
        undo.RegisterUndo(() => log.Add("second"));
        undo.EndUndoGrouping();
        undo.EndUndoGrouping();

        undo.Undo();

        Assert.Equal(["second", "first"], log);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RegistrationDuringUndo_BecomesRedo()
    {
        var undo = new UndoManager();
        var value = "new";

        void Set(string next)
        {
            var previous = value;
            value = next;
            undo.RegisterUndo(() => Set(previous));
            undo.SetActionName("Change");
        }

        undo.BeginUndoGrouping();
        Set("newer");
        undo.EndUndoGrouping();

        undo.Undo();
        Assert.Equal("new", value);
        Assert.True(undo.CanRedo);
        Assert.Equal("Change", undo.RedoActionName);

        undo.Redo();
        Assert.Equal("newer", value);
        Assert.True(undo.CanUndo);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void NewRegistration_ClearsRedoStack()
    {
        var undo = new UndoManager();
        var value = 0;

        void Set(int next)
        {
            var previous = value;
            value = next;
            undo.RegisterUndo(() => Set(previous));
        }

        Set(1);
        undo.Undo();
        Assert.True(undo.CanRedo);

        Set(2);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void IsUndoing_IsTrueOnlyWhileUndoing()
    {
        var undo = new UndoManager();
        bool? observed = null;

        undo.RegisterUndo(() => observed = undo.IsUndoing);
        Assert.False(undo.IsUndoing);
        undo.Undo();

        Assert.True(observed);
        Assert.False(undo.IsUndoing);
    }

    [Fact]
    public void EmptyGroup_IsNotAStep()
    {
        var undo = new UndoManager();

        undo.BeginUndoGrouping();
        undo.EndUndoGrouping();

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RemoveAllActions_ClearsBothStacks()
    {
        var undo = new UndoManager();
        undo.RegisterUndo(() => undo.RegisterUndo(() => { }));
        undo.RegisterUndo(() => { });
        undo.Undo();

        undo.RemoveAllActions();

        Assert.False(undo.CanUndo);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void Changed_FiresWhenAStepIsAddedUndoneOrRedone()
    {
        var undo = new UndoManager();
        var count = 0;
        undo.Changed += (_, _) => count++;

        undo.RegisterUndo(() => undo.RegisterUndo(() => { }));
        var afterRegister = count;
        undo.Undo();
        var afterUndo = count;
        undo.Redo();

        Assert.True(afterRegister >= 1);
        Assert.True(afterUndo > afterRegister);
        Assert.True(count > afterUndo);
    }

    [Fact]
    public void UndoOnEmptyStack_IsANoOp()
    {
        var undo = new UndoManager();

        undo.Undo();
        undo.Redo();

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void LevelsOfUndo_DropsOldestStep()
    {
        var undo = new UndoManager { LevelsOfUndo = 2 };
        var log = new List<int>();

        undo.RegisterUndo(() => log.Add(1));
        undo.RegisterUndo(() => log.Add(2));
        undo.RegisterUndo(() => log.Add(3));

        undo.Undo();
        undo.Undo();
        undo.Undo();

        Assert.Equal([3, 2], log);
    }
}

/// <summary>NSDocument's change count: +1 for a new step or a redo, −1 for an
/// undo. A document is clean exactly when the count returns to the save point.</summary>
public sealed class UndoManagerStepEventTests
{
    [Fact]
    public void StepChanged_ReportsDoneUndoneRedoneAndCleared()
    {
        var undo = new UndoManager();
        var kinds = new List<UndoStepKind>();
        undo.StepChanged += (_, kind) => kinds.Add(kind);

        undo.RegisterUndo(() => undo.RegisterUndo(() => { }));
        undo.Undo();
        undo.Redo();
        undo.RemoveAllActions();

        Assert.Equal([UndoStepKind.Done, UndoStepKind.Undone, UndoStepKind.Redone, UndoStepKind.Cleared], kinds);
    }

    [Fact]
    public void ARegistrationReplayedDuringUndo_IsNotANewStep()
    {
        var undo = new UndoManager();
        var kinds = new List<UndoStepKind>();
        undo.RegisterUndo(() => undo.RegisterUndo(() => { }));
        undo.StepChanged += (_, kind) => kinds.Add(kind);

        undo.Undo();

        Assert.Equal([UndoStepKind.Undone], kinds);
    }
}
