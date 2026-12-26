using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.AppModel.Workspace;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.Workspace;

/// <summary>
/// One document window's rearrangeable workspace (P9 / P10). Mirrors the macOS
/// <c>DocumentView+Workspace.swift</c> helpers and the View ▸ Workspace
/// commands of <c>AppCommands+Workspace.swift</c>
/// (spec <c>2026-07-31-rearrangeable-workspace.md</c>).
/// </summary>
/// <remarks>
/// <para>The live layout is per window (macOS scene storage); the presets live
/// in the app-wide <see cref="WorkspaceLayoutStore"/>, never in the document.</para>
/// <para>Collapse state is shared with <see cref="DocumentViewModel.IsSidebarVisible"/>
/// and <see cref="DocumentViewModel.IsInspectorVisible"/>, so the existing
/// toggles (menu, Ctrl+Alt+I) collapse the current mode's pane, and switching
/// mode restores that mode's own arrangement.</para>
/// </remarks>
public sealed class WorkspaceViewModel : ObservableObject, IDisposable
{
    private readonly DocumentViewModel _document;
    private readonly WorkspaceLayoutStore _store;
    private bool _pushingVisibility;
    private bool _disposed;

    public WorkspaceViewModel(DocumentViewModel document, WorkspaceLayoutStore store)
    {
        _document = document;
        _store = store;
        // A brand-new window inherits how the last one looked, not the factory default.
        LiveLayout = store.State.MostRecentLayout;
        PushVisibility();
        _document.PropertyChanged += OnDocumentPropertyChanged;
        _store.Changed += OnStoreChanged;
    }

    /// <summary>This window's arrangement for every mode.</summary>
    public WorkspaceLayout LiveLayout { get; private set; }

    /// <summary>The current editor mode's pane arrangement.</summary>
    public PaneLayout CurrentPaneLayout => LiveLayout[CurrentMode];

    public double SidebarWidth => CurrentPaneLayout.SidebarWidth;

    public double InspectorWidth => CurrentPaneLayout.InspectorWidth;

    /// <summary>The window's content width, used to clamp a preset on apply.</summary>
    public double AvailableWidth { get; set; }

    private EditorMode CurrentMode => _document.EditorMode switch
    {
        EditorModeKind.Lyric => EditorMode.Lyric,
        EditorModeKind.Show => EditorMode.Show,
        _ => EditorMode.Cue
    };

    // MARK: - Divider drags

    /// <summary>The inspector width for a drag of the divider (left widens).</summary>
    public static double InspectorWidthForDrag(double dragStartWidth, double translationX) =>
        InspectorDivider.Width(dragStartWidth, translationX);

    /// <summary>The sidebar width for a drag of its trailing edge (right widens).</summary>
    public static double SidebarWidthForDrag(double dragStartWidth, double translationX) =>
        ClampSidebar(dragStartWidth + translationX);

    /// <summary>Records a dragged sidebar width — in the live layout only, never
    /// in the selected preset (a preset is a snapshot).</summary>
    public void SetSidebarWidth(double width) =>
        UpdateLiveLayout(pane => pane with { SidebarWidth = ClampSidebar(width) });

    /// <summary>Records a dragged inspector width (live layout only).</summary>
    public void SetInspectorWidth(double width) =>
        UpdateLiveLayout(pane => pane with
        {
            InspectorWidth = Math.Clamp(width, CueListInspectorMetrics.MinWidth, CueListInspectorMetrics.MaxWidth)
        });

    private static double ClampSidebar(double width) => Math.Clamp(width, SidebarMetrics.MinWidth, SidebarMetrics.MaxWidth);

    // MARK: - Presets (View ▸ Workspace)

    public IReadOnlyList<string> PresetNames => _store.State.Presets.Select(preset => preset.Name).ToList();

    public string? SelectedName => _store.State.SelectedName;

    /// <summary>The built-in Default can never be overwritten.</summary>
    public bool CanOverwrite => SelectedName is { } name && name != WorkspaceLayout.DefaultName;

    /// <summary><c>Overwrite “Focus”</c> when a user preset is selected; a static
    /// title otherwise, since a disabled item with a dangling quote reads as a bug.</summary>
    public string OverwriteTitle => CanOverwrite
        ? L.F("Overwrite \u201C%@\u201D", SelectedName!)
        : L.T("Overwrite Workspace");

    /// <summary>Whether a preset can be renamed or deleted.</summary>
    public bool CanModify(string name) => name != WorkspaceLayout.DefaultName;

    public string? ValidateSaveAsName(string candidate) =>
        Message(WorkspaceNamePrompt.SaveAs(string.Empty).Validate(candidate, PresetNames));

    public string? ValidateRenameName(string currentName, string candidate) =>
        Message(WorkspaceNamePrompt.Rename(currentName).Validate(candidate, PresetNames));

    /// <summary>Snapshots this window's arrangement under <paramref name="name"/>
    /// and selects it. Returns the problem message, or <c>null</c> on success.</summary>
    public string? SaveAs(string name)
    {
        if (ValidateSaveAsName(name) is { } problem)
        {
            return problem;
        }

        _store.Save(LiveLayout.WithName(name.Trim()));
        return null;
    }

    /// <summary>Replaces the selected user preset with the live layout.</summary>
    public void Overwrite()
    {
        if (CanOverwrite)
        {
            _store.Overwrite(SelectedName!, LiveLayout);
        }
    }

    /// <summary>Returns the problem message, or <c>null</c> on success.</summary>
    public string? Rename(string name, string newName)
    {
        if (!CanModify(name))
        {
            return null;
        }

        if (ValidateRenameName(name, newName) is { } problem)
        {
            return problem;
        }

        _store.Rename(name, newName.Trim());
        return null;
    }

    /// <summary>Removes a user preset; windows keep their current arrangement.</summary>
    public void Delete(string name)
    {
        if (CanModify(name))
        {
            _store.Delete(name);
        }
    }

    /// <summary>Selects a preset and applies it to this window only.</summary>
    public void Apply(string name)
    {
        if (_store.State.Presets.FirstOrDefault(preset => preset.Name == name) is not { } preset)
        {
            return;
        }

        _store.Select(name);
        ApplyLayout(preset);
    }

    /// <summary>Restores the Default arrangement; saved workspaces stay (#894).</summary>
    public void ResetToDefault()
    {
        _store.ResetToDefault();
        ApplyLayout(WorkspaceLayout.Default);
    }

    /// <summary>Clamps a <b>copy</b> of each mode's layout to the available
    /// width — the stored preset is never rewritten, so a wide preset applied
    /// on a laptop is still wide when docked again.</summary>
    private void ApplyLayout(WorkspaceLayout workspace)
    {
        var applied = workspace;
        if (AvailableWidth > 0)
        {
            foreach (var mode in EditorModes.All)
            {
                applied = applied.With(mode, workspace[mode].Clamped(AvailableWidth));
            }
        }

        SetLiveLayout(applied.WithName(LiveLayout.Name));
    }

    // MARK: - Live layout plumbing

    private void UpdateLiveLayout(Func<PaneLayout, PaneLayout> transform)
    {
        var mode = CurrentMode;
        SetLiveLayout(LiveLayout.With(mode, transform(LiveLayout[mode])));
    }

    private void SetLiveLayout(WorkspaceLayout workspace)
    {
        if (workspace.Equals(LiveLayout))
        {
            return;
        }

        LiveLayout = workspace;
        _store.RecordLiveLayout(workspace);
        PushVisibility();
        RaiseLayoutChanged();
    }

    /// <summary>Restores the current mode's collapse flags into the window's toggles.</summary>
    private void PushVisibility()
    {
        var pane = CurrentPaneLayout;
        _pushingVisibility = true;
        try
        {
            _document.IsSidebarVisible = !pane.IsSidebarCollapsed;
            _document.IsInspectorVisible = !pane.IsInspectorCollapsed;
        }
        finally
        {
            _pushingVisibility = false;
        }
    }

    private void RaiseLayoutChanged()
    {
        OnPropertyChanged(nameof(LiveLayout));
        OnPropertyChanged(nameof(CurrentPaneLayout));
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(InspectorWidth));
    }

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DocumentViewModel.EditorMode):
                PushVisibility();
                RaiseLayoutChanged();
                break;
            case nameof(DocumentViewModel.IsSidebarVisible) when !_pushingVisibility:
                UpdateLiveLayout(pane => pane with { IsSidebarCollapsed = !_document.IsSidebarVisible });
                break;
            case nameof(DocumentViewModel.IsInspectorVisible) when !_pushingVisibility:
                UpdateLiveLayout(pane => pane with { IsInspectorCollapsed = !_document.IsInspectorVisible });
                break;
        }
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PresetNames));
        OnPropertyChanged(nameof(SelectedName));
        OnPropertyChanged(nameof(CanOverwrite));
        OnPropertyChanged(nameof(OverwriteTitle));
    }

    private static string? Message(WorkspaceNameProblem? problem) => problem is { } value ? L.T(value.Message()) : null;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _document.PropertyChanged -= OnDocumentPropertyChanged;
        _store.Changed -= OnStoreChanged;
    }
}
