using OnlyCue.Core.AppModel.Workspace;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.AppModel.Workspace;

/// <summary>Ports <c>OnlyCueTests/WorkspaceLayoutStoreTests.swift</c>.</summary>
public sealed class WorkspaceLayoutStoreTests
{
    private readonly InMemorySettingsStore _settings = new();

    private WorkspaceLayoutStore MakeStore() => new(_settings);

    private static WorkspaceLayout Named(string name) => WorkspaceLayout.Default.WithName(name);

    // MARK: - Fresh state

    [Fact]
    public void StorageKey_IsTheMacOSDefaultsKey()
    {
        Assert.Equal("workspaceLayout.v1", WorkspaceLayoutStore.StorageKey);
    }

    [Fact]
    public void FreshLaunch_HoldsOnlyTheBuiltInDefault()
    {
        var store = MakeStore();
        Assert.Equal([WorkspaceLayout.Default], store.State.Presets);
        Assert.Null(store.State.SelectedName);
        Assert.Equal(WorkspaceLayout.Default, store.State.MostRecentLayout);
    }

    [Fact]
    public void CorruptData_FallsBackToDefaultWithNoError()
    {
        _settings.SetString(WorkspaceLayoutStore.StorageKey, "not json");
        var store = MakeStore();
        Assert.Equal([WorkspaceLayout.Default], store.State.Presets);
        Assert.Null(store.State.SelectedName);
    }

    [Fact]
    public void Decode_ReinsertsTheBuiltInDefaultFirst()
    {
        const string json = """
            {"presets":[{"name":"Focus","layoutsByMode":{}}],"mostRecentLayout":{"name":"Focus","layoutsByMode":{}}}
            """;
        var state = WorkspaceLayoutStore.Decode(json);
        Assert.Equal(["Default", "Focus"], state.Presets.Select(preset => preset.Name));
    }

    // MARK: - Save / select

    [Fact]
    public void Save_AddsThePresetAndSelectsIt()
    {
        var store = MakeStore();
        store.Save(Named("Focus").With(EditorMode.Lyric, new PaneLayout(300, false, 400, false)));

        Assert.Equal(["Default", "Focus"], store.State.Presets.Select(preset => preset.Name));
        Assert.Equal("Focus", store.State.SelectedName);
        Assert.Equal("Focus", store.SelectedPreset?.Name);
    }

    [Fact]
    public void Save_PersistsAcrossStoreInstances()
    {
        MakeStore().Save(Named("Focus").With(EditorMode.Show, new PaneLayout(320, false, 340, true)));

        var reloaded = MakeStore();
        Assert.Equal(2, reloaded.State.Presets.Count);
        Assert.Equal(340, reloaded.State.Presets[1][EditorMode.Show].InspectorWidth);
        Assert.True(reloaded.State.Presets[1][EditorMode.Show].IsInspectorCollapsed);
        Assert.Equal("Focus", reloaded.State.SelectedName);
    }

    [Fact]
    public void Save_WithAnExistingName_ReplacesRatherThanDuplicates()
    {
        var store = MakeStore();
        var focus = Named("Focus");
        store.Save(focus);
        store.Save(focus.With(EditorMode.Cue, focus[EditorMode.Cue] with { InspectorWidth = 400 }));

        Assert.Equal(["Default", "Focus"], store.State.Presets.Select(preset => preset.Name));
        Assert.Equal(400, store.State.Presets[1][EditorMode.Cue].InspectorWidth);
    }

    // MARK: - The built-in preset is protected

    [Fact]
    public void Delete_RefusesTheBuiltInDefault()
    {
        var store = MakeStore();
        store.Delete(WorkspaceLayout.DefaultName);
        Assert.Equal([WorkspaceLayout.Default], store.State.Presets);
    }

    [Fact]
    public void Overwrite_RefusesTheBuiltInDefault()
    {
        var store = MakeStore();
        store.Overwrite(
            WorkspaceLayout.DefaultName,
            WorkspaceLayout.Uniform(WorkspaceLayout.DefaultName, PaneLayout.Default with { InspectorWidth = 400 }));
        Assert.Equal([WorkspaceLayout.Default], store.State.Presets);
    }

    [Fact]
    public void Overwrite_ReplacesInPlace_KeepingThePresetsName()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        store.Save(Named("Wide"));

        store.Overwrite("Focus", Named("Whatever").With(EditorMode.Cue, PaneLayout.Default with { InspectorWidth = 380 }));

        Assert.Equal(["Default", "Focus", "Wide"], store.State.Presets.Select(preset => preset.Name));
        Assert.Equal(380, store.State.Presets[1][EditorMode.Cue].InspectorWidth);
        Assert.Equal("Focus", store.State.SelectedName);
    }

    [Fact]
    public void Rename_RefusesTheBuiltInDefault()
    {
        var store = MakeStore();
        store.Rename(WorkspaceLayout.DefaultName, "Mine");
        Assert.Equal(["Default"], store.State.Presets.Select(preset => preset.Name));
    }

    // MARK: - Rename / delete

    [Fact]
    public void Rename_MovesThePresetAndFollowsTheSelection()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        store.Rename("Focus", "Tight");

        Assert.Equal(["Default", "Tight"], store.State.Presets.Select(preset => preset.Name));
        Assert.Equal("Tight", store.State.SelectedName);
    }

    [Fact]
    public void Rename_ToAnExistingName_IsRefused()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        store.Save(Named("Wide"));

        store.Rename("Focus", "Wide");

        Assert.Equal(["Default", "Focus", "Wide"], store.State.Presets.Select(preset => preset.Name));
    }

    [Fact]
    public void Rename_TrimsTheNewName()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        store.Rename("Focus", "  Tight \n");
        Assert.Equal(["Default", "Tight"], store.State.Presets.Select(preset => preset.Name));
    }

    [Fact]
    public void Delete_RemovesThePresetAndClearsTheSelection()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        store.Delete("Focus");

        Assert.Equal([WorkspaceLayout.Default], store.State.Presets);
        Assert.Null(store.State.SelectedName);
    }

    // MARK: - Live layout

    [Fact]
    public void RecordLiveLayout_DoesNotTouchTheSelectedPreset()
    {
        var store = MakeStore();
        var focus = Named("Focus");
        store.Save(focus);

        store.RecordLiveLayout(focus.With(EditorMode.Cue, focus[EditorMode.Cue] with { InspectorWidth = 400 }));

        Assert.Equal(400, store.State.MostRecentLayout[EditorMode.Cue].InspectorWidth);
        Assert.Equal(CueListInspectorMetrics.IdealWidth, store.State.Presets[1][EditorMode.Cue].InspectorWidth);
        Assert.Equal("Focus", store.State.SelectedName);
    }

    [Fact]
    public void RecordLiveLayout_SurvivesRelaunchSoNewWindowsInheritIt()
    {
        var dragged = WorkspaceLayout.Default.With(
            EditorMode.Cue, PaneLayout.Default with { IsInspectorCollapsed = true });
        MakeStore().RecordLiveLayout(dragged);

        Assert.True(MakeStore().State.MostRecentLayout[EditorMode.Cue].IsInspectorCollapsed);
    }

    [Fact]
    public void RecordLiveLayout_WithNoChange_DoesNotRepersist()
    {
        var counting = new WriteCountingSettings();
        var store = new WorkspaceLayoutStore(counting);
        var dragged = WorkspaceLayout.Default.With(
            EditorMode.Cue, PaneLayout.Default with { IsInspectorCollapsed = true });

        store.RecordLiveLayout(dragged);
        Assert.Equal(1, counting.SetCount);

        store.RecordLiveLayout(dragged);
        Assert.Equal(1, counting.SetCount);
    }

    [Fact]
    public void Mutations_RaiseChanged_OnlyWhenTheStateChanges()
    {
        var store = MakeStore();
        var raised = 0;
        store.Changed += (_, _) => raised++;

        store.Select(null);
        store.Save(Named("Focus"));

        Assert.Equal(1, raised);
    }

    // MARK: - Reset

    [Fact]
    public void ResetToDefault_SelectsDefault_AndKeepsSavedPresets()
    {
        var store = MakeStore();
        store.Save(Named("Focus"));
        var saved = store.State.Presets;

        store.ResetToDefault();

        Assert.Equal(saved, store.State.Presets);
        Assert.Equal(WorkspaceLayout.DefaultName, store.State.SelectedName);
        Assert.Equal(WorkspaceLayout.Default, store.State.MostRecentLayout);
        Assert.Contains(MakeStore().State.Presets, preset => preset.Name == "Focus"); // after a relaunch
    }

    /// <summary>Counts writes so a redundant mutation can be proven not to
    /// re-persist — byte equality cannot tell "no write" from "same bytes".</summary>
    private sealed class WriteCountingSettings : ISettingsStore
    {
        private readonly InMemorySettingsStore _inner = new();

        public int SetCount { get; private set; }

        public string? GetString(string key) => _inner.GetString(key);

        public void SetString(string key, string value)
        {
            SetCount++;
            _inner.SetString(key, value);
        }

        public void Remove(string key) => _inner.Remove(key);

        public bool Contains(string key) => _inner.Contains(key);
    }
}
