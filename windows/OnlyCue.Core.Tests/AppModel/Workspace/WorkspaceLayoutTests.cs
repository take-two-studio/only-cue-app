using System.Text.Json;
using OnlyCue.Core.AppModel.Workspace;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.AppModel.Workspace;

/// <summary>Ports <c>OnlyCueTests/WorkspaceLayoutTests.swift</c>. Swift mutates
/// a value-type copy; the C# layout is immutable, so the edits become
/// <see cref="WorkspaceLayout.With"/> / <see cref="WorkspaceLayout.WithName"/>.</summary>
public sealed class WorkspaceLayoutTests
{
    [Fact]
    public void Default_GivesEveryModeTheDefaultPaneLayout()
    {
        var workspace = WorkspaceLayout.Default;
        Assert.Equal(WorkspaceLayout.DefaultName, workspace.Name);
        foreach (var mode in EditorModes.All)
        {
            Assert.Equal(PaneLayout.Default, workspace[mode]);
        }
    }

    [Fact]
    public void Subscript_StoresPerMode()
    {
        var workspace = WorkspaceLayout.Default.With(EditorMode.Lyric, PaneLayout.Default with { InspectorWidth = 400 });

        Assert.Equal(400, workspace[EditorMode.Lyric].InspectorWidth);
        Assert.Equal(CueListInspectorMetrics.IdealWidth, workspace[EditorMode.Cue].InspectorWidth);
    }

    [Fact]
    public void Subscript_UnsetMode_FallsBackToTheDefaultPaneLayout()
    {
        const string json = """{"name":"Legacy","layoutsByMode":{}}""";
        var workspace = JsonSerializer.Deserialize<WorkspaceLayout>(json)!;
        Assert.Equal(PaneLayout.Default, workspace[EditorMode.Show]);
    }

    [Fact]
    public void EncodesLayoutsAsAJsonObject_NotAnArray()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(WorkspaceLayout.Default));
        var byMode = json.RootElement.GetProperty("layoutsByMode");
        Assert.Equal(JsonValueKind.Object, byMode.ValueKind);
        Assert.Equal(
            EditorModes.All.Select(mode => mode.RawValue()).ToHashSet(),
            byMode.EnumerateObject().Select(property => property.Name).ToHashSet());
    }

    [Fact]
    public void RoundTrip()
    {
        var workspace = WorkspaceLayout.Default
            .WithName("Focus")
            .With(EditorMode.Show, new PaneLayout(300, true, 400, false));

        var json = JsonSerializer.Serialize(workspace);

        Assert.Equal(workspace, JsonSerializer.Deserialize<WorkspaceLayout>(json));
    }

    [Fact]
    public void IsBuiltIn_OnlyForTheDefaultName()
    {
        Assert.True(WorkspaceLayout.Default.IsBuiltIn);
        Assert.False(WorkspaceLayout.Default.WithName("Focus").IsBuiltIn);
    }

    [Fact]
    public void With_DoesNotMutateTheOriginal()
    {
        var original = WorkspaceLayout.Default;
        _ = original.With(EditorMode.Cue, PaneLayout.Default with { InspectorWidth = 400 });
        Assert.Equal(PaneLayout.Default, original[EditorMode.Cue]);
    }
}
