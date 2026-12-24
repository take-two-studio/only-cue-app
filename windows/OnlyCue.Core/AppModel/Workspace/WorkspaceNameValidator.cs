namespace OnlyCue.Core.AppModel.Workspace;

/// <summary>Why a workspace name cannot be used. Mirrors Swift
/// <c>WorkspaceNameProblem</c> (<c>OnlyCue/UI/Workspace/WorkspaceNameSheet.swift</c>).</summary>
public enum WorkspaceNameProblem
{
    Empty,
    Reserved,
    Duplicate
}

public static class WorkspaceNameProblems
{
    public static string Message(this WorkspaceNameProblem problem) => problem switch
    {
        WorkspaceNameProblem.Empty => "Enter a name.",
        WorkspaceNameProblem.Reserved => $"\"{WorkspaceLayout.DefaultName}\" is reserved for the built-in workspace.",
        WorkspaceNameProblem.Duplicate => "A workspace with that name already exists.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem))
    };
}

/// <summary>Pure name rules for the Save As / Rename sheet. Mirrors Swift
/// <c>WorkspaceNameValidator</c>.</summary>
public static class WorkspaceNameValidator
{
    /// <param name="allowing">The name being renamed <i>from</i>, which may
    /// collide with itself — otherwise opening Rename and pressing Save without
    /// editing would report a duplicate.</param>
    public static WorkspaceNameProblem? Validate(string candidate, IEnumerable<string> existingNames, string? allowing)
    {
        var trimmed = candidate.Trim();
        if (trimmed.Length == 0)
        {
            return WorkspaceNameProblem.Empty;
        }

        if (trimmed == WorkspaceLayout.DefaultName)
        {
            return WorkspaceNameProblem.Reserved;
        }

        if (trimmed == allowing)
        {
            return null;
        }

        return existingNames.Contains(trimmed, StringComparer.Ordinal) ? WorkspaceNameProblem.Duplicate : null;
    }
}

/// <summary>What a workspace name sheet is opened for. Mirrors Swift
/// <c>WorkspaceNamePrompt</c>.</summary>
public sealed record WorkspaceNamePrompt
{
    private WorkspaceNamePrompt(string? renaming, string initialName)
    {
        CurrentName = renaming;
        InitialName = initialName;
    }

    /// <summary>The name allowed to collide with itself: the preset being
    /// renamed, or <c>null</c> for Save As.</summary>
    public string? CurrentName { get; }

    public string InitialName { get; }

    public bool IsRename => CurrentName is not null;

    public string Title => IsRename ? "Rename Workspace" : "Save Workspace";

    public string ConfirmTitle => IsRename ? "Rename" : "Save";

    public static WorkspaceNamePrompt SaveAs(string initialName) => new(null, initialName);

    public static WorkspaceNamePrompt Rename(string currentName) => new(currentName, currentName);

    /// <summary>The problem with <paramref name="candidate"/> against the
    /// store's presets, honouring this prompt's own name.</summary>
    public WorkspaceNameProblem? Validate(string candidate, IEnumerable<string> existingNames) =>
        WorkspaceNameValidator.Validate(candidate, existingNames, CurrentName);
}

/// <summary>
/// Whether a broadcast menu command belongs to this window — layout is a
/// per-window property. Mirrors Swift <c>WindowScope</c>
/// (<c>OnlyCue/UI/Workspace/FrontmostWindowGate.swift</c>).
/// </summary>
public static class WindowScope
{
    /// <param name="openWindowCount">With exactly one document window,
    /// activation state is ignored: a dialog or panel can hold focus while the
    /// document window is plainly the target.</param>
    public static bool ShouldHandle(bool isFrontmost, int openWindowCount)
    {
        if (openWindowCount <= 0)
        {
            return false;
        }

        return openWindowCount == 1 || isFrontmost;
    }
}
