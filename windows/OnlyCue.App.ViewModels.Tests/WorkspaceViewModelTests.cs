using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Workspace;
using OnlyCue.Core.AppModel.Workspace;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// The rearrangeable workspace of one document window (P9 / P10). Mirrors the
/// macOS <c>DocumentView+Workspace.swift</c> and <c>AppCommands+Workspace.swift</c>
/// behaviour of spec <c>2026-07-31-rearrangeable-workspace.md</c>.
/// </summary>
public sealed class WorkspaceViewModelTests : IDisposable
{
    private readonly InMemorySettingsStore _settings = new();
    private readonly WorkspaceLayoutStore _store;
    private readonly List<IDisposable> _disposables = [];

    public WorkspaceViewModelTests()
    {
        _store = new WorkspaceLayoutStore(_settings);
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }
    }

    private DocumentViewModel MakeDocument()
    {
        var services = new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), _settings);
        var document = new DocumentViewModel(CueListDocument.CreateNew(), null, services);
        _disposables.Add(document);
        return document;
    }

    private (DocumentViewModel Document, WorkspaceViewModel Workspace) Make(double availableWidth = 1280)
    {
        var document = MakeDocument();
        var workspace = new WorkspaceViewModel(document, _store) { AvailableWidth = availableWidth };
        _disposables.Add(workspace);
        return (document, workspace);
    }

    // MARK: - Live layout

    [Fact]
    public void NewWindow_StartsFromTheDefaultLayout()
    {
        var (document, workspace) = Make();

        Assert.Equal(PaneLayout.Default, workspace.CurrentPaneLayout);
        Assert.Equal(SidebarMetrics.IdealWidth, workspace.SidebarWidth);
        Assert.Equal(CueListInspectorMetrics.IdealWidth, workspace.InspectorWidth);
        Assert.True(document.IsSidebarVisible);
        Assert.True(document.IsInspectorVisible);
    }

    [Fact]
    public void DraggingTheInspector_UpdatesTheLiveLayoutAndRecordsIt()
    {
        var (_, workspace) = Make();

        workspace.SetInspectorWidth(392);

        Assert.Equal(392, workspace.InspectorWidth);
        Assert.Equal(392, _store.State.MostRecentLayout[EditorMode.Cue].InspectorWidth);
    }

    [Fact]
    public void DraggedWidths_AreClampedToThePaneRanges()
    {
        var (_, workspace) = Make();

        workspace.SetInspectorWidth(1000);
        workspace.SetSidebarWidth(10);

        Assert.Equal(CueListInspectorMetrics.MaxWidth, workspace.InspectorWidth);
        Assert.Equal(SidebarMetrics.MinWidth, workspace.SidebarWidth);
    }

    [Fact]
    public void DragRules_FollowTheDividerArithmetic()
    {
        // Dragging the inspector divider left widens the inspector; dragging
        // the sidebar edge right widens the sidebar.
        Assert.Equal(380, WorkspaceViewModel.InspectorWidthForDrag(360, -20));
        Assert.Equal(CueListInspectorMetrics.MinWidth, WorkspaceViewModel.InspectorWidthForDrag(360, 200));
        Assert.Equal(300, WorkspaceViewModel.SidebarWidthForDrag(240, 60));
        Assert.Equal(SidebarMetrics.MaxWidth, WorkspaceViewModel.SidebarWidthForDrag(240, 500));
        Assert.Equal(SidebarMetrics.MinWidth, WorkspaceViewModel.SidebarWidthForDrag(260, -100));
    }

    [Fact]
    public void LayoutChanges_RaiseCurrentPaneLayoutChanged()
    {
        var (_, workspace) = Make();
        var raised = new List<string?>();
        workspace.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        workspace.SetSidebarWidth(300);

        Assert.Contains(nameof(WorkspaceViewModel.CurrentPaneLayout), raised);
    }

    [Fact]
    public void TogglingTheInspector_CollapsesItWithoutLosingItsWidth()
    {
        var (document, workspace) = Make();
        workspace.SetInspectorWidth(390);

        document.IsInspectorVisible = false;

        Assert.True(workspace.CurrentPaneLayout.IsInspectorCollapsed);
        Assert.Equal(390, workspace.InspectorWidth);

        document.IsInspectorVisible = true;

        Assert.False(workspace.CurrentPaneLayout.IsInspectorCollapsed);
        Assert.Equal(390, workspace.InspectorWidth);
    }

    [Fact]
    public void TogglingTheSidebar_CollapsesIt()
    {
        var (document, workspace) = Make();

        document.IsSidebarVisible = false;

        Assert.True(workspace.CurrentPaneLayout.IsSidebarCollapsed);
        Assert.True(_store.State.MostRecentLayout[EditorMode.Cue].IsSidebarCollapsed);
    }

    [Fact]
    public void EachEditorMode_RemembersItsOwnArrangement()
    {
        var (document, workspace) = Make();
        workspace.SetInspectorWidth(400);

        document.EditorMode = EditorModeKind.Show;

        Assert.Equal(CueListInspectorMetrics.IdealWidth, workspace.InspectorWidth);
        document.IsInspectorVisible = false;
        document.IsSidebarVisible = false;

        document.EditorMode = EditorModeKind.Cue;

        Assert.Equal(400, workspace.InspectorWidth);
        Assert.True(document.IsInspectorVisible);
        Assert.True(document.IsSidebarVisible);

        document.EditorMode = EditorModeKind.Show;

        Assert.False(document.IsInspectorVisible);
        Assert.False(document.IsSidebarVisible);
    }

    [Fact]
    public void ANewWindow_InheritsTheMostRecentLayout()
    {
        var (_, first) = Make();
        first.SetSidebarWidth(300);

        var (document, second) = Make();

        Assert.Equal(300, second.SidebarWidth);
        Assert.True(document.IsSidebarVisible);
    }

    [Fact]
    public void ANewWindow_SeedsTheVisibilityTogglesFromTheLayout()
    {
        var (firstDocument, _) = Make();
        firstDocument.IsInspectorVisible = false;

        var (document, _) = Make();

        Assert.False(document.IsInspectorVisible);
    }

    [Fact]
    public void LayoutNeverEntersTheDocument()
    {
        var (document, workspace) = Make();

        workspace.SetInspectorWidth(380);
        document.IsSidebarVisible = false;

        Assert.False(document.IsDirty);
        Assert.False(document.Undo.CanUndo);
    }

    // MARK: - Presets

    [Fact]
    public void SaveAs_SnapshotsEveryModeAndSelectsIt()
    {
        var (document, workspace) = Make();
        workspace.SetInspectorWidth(400);
        document.EditorMode = EditorModeKind.Lyric;
        document.IsSidebarVisible = false;

        var problem = workspace.SaveAs("  Focus ");

        Assert.Null(problem);
        var focus = Assert.Single(_store.State.Presets, preset => preset.Name == "Focus");
        Assert.Equal(400, focus[EditorMode.Cue].InspectorWidth);
        Assert.True(focus[EditorMode.Lyric].IsSidebarCollapsed);
        Assert.Equal("Focus", workspace.SelectedName);
        Assert.Equal(new[] { "Default", "Focus" }, workspace.PresetNames);
    }

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("   ", "Enter a name.")]
    [InlineData("Default", "\"Default\" is reserved for the built-in workspace.")]
    [InlineData("Focus", "A workspace with that name already exists.")]
    public void SaveAs_RefusesInvalidNamesWithAMessage(string name, string message)
    {
        var (_, workspace) = Make();
        workspace.SaveAs("Focus");
        var before = _store.State;

        Assert.Equal(message, workspace.ValidateSaveAsName(name));
        Assert.Equal(message, workspace.SaveAs(name));
        Assert.Equal(before, _store.State);
    }

    [Fact]
    public void DraggingAfterSelecting_NeverRewritesThePreset()
    {
        var (_, workspace) = Make();
        workspace.SaveAs("Focus");
        var focus = _store.State.Presets.Single(preset => preset.Name == "Focus");

        workspace.SetInspectorWidth(345);
        workspace.SetSidebarWidth(320);

        Assert.Equal(focus, _store.State.Presets.Single(preset => preset.Name == "Focus"));
        Assert.Equal("Focus", workspace.SelectedName);
    }

    [Fact]
    public void Overwrite_ReplacesTheSelectedPresetWithTheLiveLayout()
    {
        var (_, workspace) = Make();
        workspace.SaveAs("Focus");
        workspace.SetInspectorWidth(345);

        Assert.True(workspace.CanOverwrite);
        Assert.Equal("Overwrite \u201CFocus\u201D", workspace.OverwriteTitle);
        workspace.Overwrite();

        Assert.Equal(345, _store.State.Presets.Single(preset => preset.Name == "Focus")[EditorMode.Cue].InspectorWidth);
    }

    [Fact]
    public void TheBuiltInDefault_CanNeitherBeOverwrittenRenamedNorDeleted()
    {
        var (_, workspace) = Make();
        workspace.Apply("Default");
        workspace.SetInspectorWidth(345);

        Assert.False(workspace.CanOverwrite);
        Assert.Equal("Overwrite Workspace", workspace.OverwriteTitle);
        workspace.Overwrite();
        workspace.Delete("Default");
        workspace.Rename("Default", "Mine");

        Assert.Equal(WorkspaceLayout.Default, _store.State.Presets[0]);
        Assert.False(workspace.CanModify("Default"));
    }

    [Fact]
    public void WithNothingSelected_OverwriteIsDisabled()
    {
        var (_, workspace) = Make();

        Assert.Null(workspace.SelectedName);
        Assert.False(workspace.CanOverwrite);
        Assert.Equal("Overwrite Workspace", workspace.OverwriteTitle);
    }

    [Fact]
    public void Rename_ValidatesAndKeepsTheSelection()
    {
        var (_, workspace) = Make();
        workspace.SaveAs("Focus");
        workspace.SaveAs("Wide");

        Assert.Null(workspace.ValidateRenameName("Focus", "Focus"));
        Assert.Equal("A workspace with that name already exists.", workspace.Rename("Focus", "Wide"));
        Assert.Null(workspace.Rename("Wide", "Very Wide"));

        Assert.Equal(new[] { "Default", "Focus", "Very Wide" }, workspace.PresetNames);
        Assert.Equal("Very Wide", workspace.SelectedName);
    }

    [Fact]
    public void Delete_RemovesThePresetButKeepsTheWindowArrangement()
    {
        var (_, workspace) = Make();
        workspace.SetInspectorWidth(380);
        workspace.SaveAs("Focus");

        workspace.Delete("Focus");

        Assert.Equal(new[] { "Default" }, workspace.PresetNames);
        Assert.Null(workspace.SelectedName);
        Assert.Equal(380, workspace.InspectorWidth);
    }

    [Fact]
    public void Apply_RestoresThePresetForEveryMode()
    {
        var (document, workspace) = Make();
        workspace.SetInspectorWidth(400);
        document.IsSidebarVisible = false;
        workspace.SaveAs("Focus");
        workspace.Apply("Default");

        Assert.Equal(CueListInspectorMetrics.IdealWidth, workspace.InspectorWidth);
        Assert.True(document.IsSidebarVisible);

        workspace.Apply("Focus");

        Assert.Equal("Focus", workspace.SelectedName);
        Assert.Equal(400, workspace.InspectorWidth);
        Assert.False(document.IsSidebarVisible);
    }

    [Fact]
    public void Apply_ClampsACopyToANarrowWindow()
    {
        var (_, workspace) = Make();
        workspace.SetInspectorWidth(400);
        workspace.SetSidebarWidth(320);
        workspace.SaveAs("Wide");

        workspace.AvailableWidth = 1180; // 1180 − 560 centre − 320 sidebar = 300: below the inspector's minimum
        workspace.Apply("Wide");

        Assert.True(workspace.CurrentPaneLayout.IsInspectorCollapsed);
        var stored = _store.State.Presets.Single(preset => preset.Name == "Wide");
        Assert.Equal(400, stored[EditorMode.Cue].InspectorWidth);
        Assert.False(stored[EditorMode.Cue].IsInspectorCollapsed);
    }

    [Fact]
    public void Apply_AffectsOnlyThisWindow()
    {
        var (_, first) = Make();
        var (_, second) = Make();
        first.SetInspectorWidth(400);
        first.SaveAs("Focus");

        second.Apply("Default");
        first.SetInspectorWidth(350);

        Assert.Equal(350, first.InspectorWidth);
        Assert.Equal(CueListInspectorMetrics.IdealWidth, second.InspectorWidth);
    }

    [Fact]
    public void ApplyingAnUnknownName_DoesNothing()
    {
        var (_, workspace) = Make();
        workspace.SetInspectorWidth(380);

        workspace.Apply("Nope");

        Assert.Equal(380, workspace.InspectorWidth);
        Assert.Null(workspace.SelectedName);
    }

    [Fact]
    public void ResetToDefault_RestoresTheDefaultLayout_AndKeepsSavedWorkspaces()
    {
        var (document, workspace) = Make();
        workspace.SetInspectorWidth(400);
        document.IsInspectorVisible = false;
        workspace.SaveAs("Focus");

        workspace.ResetToDefault();

        Assert.Equal(new[] { "Default", "Focus" }, workspace.PresetNames);
        Assert.Equal("Default", workspace.SelectedName);
        Assert.Equal(PaneLayout.Default, workspace.CurrentPaneLayout);
        Assert.True(document.IsInspectorVisible);

        workspace.Apply("Focus");
        Assert.Equal(400, workspace.InspectorWidth);
        Assert.False(document.IsInspectorVisible);
    }

    [Fact]
    public void PresetChangesFromAnotherWindow_RaisePresetNamesChanged()
    {
        var (_, first) = Make();
        var (_, second) = Make();
        var raised = new List<string?>();
        second.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        first.SaveAs("Focus");

        Assert.Contains(nameof(WorkspaceViewModel.PresetNames), raised);
        Assert.Equal(new[] { "Default", "Focus" }, second.PresetNames);
    }

    [Fact]
    public void Presets_PersistInSettings()
    {
        var (_, workspace) = Make();
        workspace.SaveAs("Focus");

        var reloaded = new WorkspaceLayoutStore(_settings);

        Assert.Contains(reloaded.State.Presets, preset => preset.Name == "Focus");
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var (document, workspace) = Make();
        workspace.Dispose();

        document.IsInspectorVisible = false;

        Assert.False(workspace.CurrentPaneLayout.IsInspectorCollapsed);
    }
}
