using OnlyCue.Core.AppModel.Workspace;

namespace OnlyCue.Core.Tests.AppModel.Workspace;

/// <summary>Ports <c>OnlyCueTests/WorkspaceNameValidationTests.swift</c> and
/// <c>OnlyCueTests/FrontmostWindowGateTests.swift</c> (the
/// <c>WindowScope</c> decision).</summary>
public sealed class WorkspaceNameValidationTests
{
    private readonly string[] _existing = ["Default", "Focus", "Wide"];

    [Fact]
    public void ValidName_IsAccepted()
    {
        Assert.Null(WorkspaceNameValidator.Validate("Tight", _existing, allowing: null));
    }

    [Fact]
    public void EmptyName_IsRejected()
    {
        Assert.Equal(WorkspaceNameProblem.Empty, WorkspaceNameValidator.Validate("", _existing, allowing: null));
    }

    [Fact]
    public void WhitespaceOnlyName_IsRejected()
    {
        Assert.Equal(WorkspaceNameProblem.Empty, WorkspaceNameValidator.Validate("   \n", _existing, allowing: null));
    }

    [Fact]
    public void TheReservedDefaultName_IsRejected()
    {
        Assert.Equal(WorkspaceNameProblem.Reserved, WorkspaceNameValidator.Validate("Default", _existing, allowing: null));
    }

    [Fact]
    public void DuplicateName_IsRejected()
    {
        Assert.Equal(WorkspaceNameProblem.Duplicate, WorkspaceNameValidator.Validate("Focus", _existing, allowing: null));
    }

    [Fact]
    public void RenamingAPresetToItsOwnName_IsAccepted()
    {
        Assert.Null(WorkspaceNameValidator.Validate("Focus", _existing, allowing: "Focus"));
    }

    [Fact]
    public void SurroundingWhitespace_IsTrimmedBeforeComparison()
    {
        Assert.Equal(WorkspaceNameProblem.Duplicate, WorkspaceNameValidator.Validate("  Focus  ", _existing, allowing: null));
    }

    [Fact]
    public void EveryProblem_HasANonEmptyMessage()
    {
        foreach (var problem in Enum.GetValues<WorkspaceNameProblem>())
        {
            Assert.False(string.IsNullOrEmpty(problem.Message()), $"{problem} needs a message");
        }
    }

    [Fact]
    public void Prompt_TitlesAndCurrentName_FollowTheKind()
    {
        var saveAs = WorkspaceNamePrompt.SaveAs("Untitled");
        Assert.Equal("Save Workspace", saveAs.Title);
        Assert.Equal("Save", saveAs.ConfirmTitle);
        Assert.Null(saveAs.CurrentName);

        var rename = WorkspaceNamePrompt.Rename("Focus");
        Assert.Equal("Rename Workspace", rename.Title);
        Assert.Equal("Rename", rename.ConfirmTitle);
        Assert.Equal("Focus", rename.CurrentName);
        Assert.Equal("Focus", rename.InitialName);
    }

    // MARK: - FrontmostWindowGateTests (WindowScope)

    [Fact]
    public void SingleWindow_AlwaysHandles()
    {
        Assert.True(WindowScope.ShouldHandle(isFrontmost: false, openWindowCount: 1));
        Assert.True(WindowScope.ShouldHandle(isFrontmost: true, openWindowCount: 1));
    }

    [Fact]
    public void MultipleWindows_OnlyTheFrontmostHandles()
    {
        Assert.True(WindowScope.ShouldHandle(isFrontmost: true, openWindowCount: 2));
        Assert.False(WindowScope.ShouldHandle(isFrontmost: false, openWindowCount: 2));
    }

    [Fact]
    public void ZeroWindows_DoesNotHandle()
    {
        Assert.False(WindowScope.ShouldHandle(isFrontmost: false, openWindowCount: 0));
    }
}
