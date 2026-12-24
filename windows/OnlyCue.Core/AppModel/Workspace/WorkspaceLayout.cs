using System.Text.Json.Serialization;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.AppModel.Workspace;

/// <summary>
/// A named snapshot of the pane arrangement for every editor mode. Mirrors
/// Swift <c>WorkspaceLayout</c> (<c>OnlyCue/UI/Workspace/WorkspaceLayout.swift</c>).
/// </summary>
/// <remarks>
/// <para>A preset is a snapshot, not a live binding: dragging a divider after
/// selecting "Focus" changes the window, never "Focus". Immutable here (Swift's
/// is a value type), so edits are <see cref="With"/> / <see cref="WithName"/>.</para>
/// <para>Layouts are keyed by <see cref="EditorModes.RawValue"/>, so the JSON is
/// Swift's readable <c>{"name":…,"layoutsByMode":{"cue":{…},…}}</c>.</para>
/// </remarks>
public sealed class WorkspaceLayout : IEquatable<WorkspaceLayout>
{
    public const string DefaultName = "Default";

    private readonly Dictionary<string, PaneLayout> _layoutsByMode;

    [JsonConstructor]
    public WorkspaceLayout(string name, IReadOnlyDictionary<string, PaneLayout>? layoutsByMode)
    {
        Name = name;
        _layoutsByMode = layoutsByMode is null
            ? new Dictionary<string, PaneLayout>(StringComparer.Ordinal)
            : new Dictionary<string, PaneLayout>(layoutsByMode, StringComparer.Ordinal);
    }

    [JsonPropertyName("name")]
    public string Name { get; }

    [JsonPropertyName("layoutsByMode")]
    public IReadOnlyDictionary<string, PaneLayout> LayoutsByMode => _layoutsByMode;

    /// <summary>The built-in preset. It can be neither renamed, overwritten nor
    /// deleted.</summary>
    public static WorkspaceLayout Default { get; } = Uniform(DefaultName, PaneLayout.Default);

    [JsonIgnore]
    public bool IsBuiltIn => Name == DefaultName;

    /// <summary>The layout for <paramref name="mode"/>; a mode an older build
    /// never stored falls back to <see cref="PaneLayout.Default"/>.</summary>
    public PaneLayout this[EditorMode mode] =>
        _layoutsByMode.TryGetValue(mode.RawValue(), out var layout) ? layout : PaneLayout.Default;

    /// <summary>A workspace giving every mode the same layout.</summary>
    public static WorkspaceLayout Uniform(string name, PaneLayout layout) =>
        new(name, EditorModes.All.ToDictionary(mode => mode.RawValue(), _ => layout));

    /// <summary>A copy with <paramref name="mode"/>'s layout replaced.</summary>
    public WorkspaceLayout With(EditorMode mode, PaneLayout layout)
    {
        var copy = new Dictionary<string, PaneLayout>(_layoutsByMode, StringComparer.Ordinal)
        {
            [mode.RawValue()] = layout
        };
        return new WorkspaceLayout(Name, copy);
    }

    /// <summary>A copy under another name.</summary>
    public WorkspaceLayout WithName(string name) => new(name, _layoutsByMode);

    public bool Equals(WorkspaceLayout? other) =>
        other is not null
        && other.Name == Name
        && other._layoutsByMode.Count == _layoutsByMode.Count
        && _layoutsByMode.All(pair => other._layoutsByMode.TryGetValue(pair.Key, out var layout) && layout == pair.Value);

    public override bool Equals(object? obj) => Equals(obj as WorkspaceLayout);

    public override int GetHashCode() => HashCode.Combine(Name, _layoutsByMode.Count);

    public override string ToString() => $"WorkspaceLayout({Name})";
}

/// <summary>
/// Everything persisted under <c>"workspaceLayout.v1"</c>. Mirrors Swift
/// <c>WorkspaceState</c> (<c>OnlyCue/App/WorkspaceLayoutStore.swift</c>).
/// </summary>
public sealed class WorkspaceState : IEquatable<WorkspaceState>
{
    [JsonConstructor]
    public WorkspaceState(
        IReadOnlyList<WorkspaceLayout> presets,
        string? selectedName,
        WorkspaceLayout mostRecentLayout)
    {
        Presets = presets.ToArray();
        SelectedName = selectedName;
        MostRecentLayout = mostRecentLayout;
    }

    [JsonPropertyName("presets")]
    public IReadOnlyList<WorkspaceLayout> Presets { get; }

    /// <summary>Omitted from the JSON when <c>null</c>, as Swift's encoder does.</summary>
    [JsonPropertyName("selectedName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedName { get; }

    /// <summary>The arrangement the frontmost window last had, so a brand-new
    /// window inherits it rather than the factory default.</summary>
    [JsonPropertyName("mostRecentLayout")]
    public WorkspaceLayout MostRecentLayout { get; }

    public static WorkspaceState Default { get; } =
        new([WorkspaceLayout.Default], null, WorkspaceLayout.Default);

    public WorkspaceState WithPresets(IReadOnlyList<WorkspaceLayout> presets) =>
        new(presets, SelectedName, MostRecentLayout);

    public WorkspaceState WithSelectedName(string? selectedName) =>
        new(Presets, selectedName, MostRecentLayout);

    public WorkspaceState WithMostRecentLayout(WorkspaceLayout mostRecentLayout) =>
        new(Presets, SelectedName, mostRecentLayout);

    public bool Equals(WorkspaceState? other) =>
        other is not null
        && other.SelectedName == SelectedName
        && other.MostRecentLayout.Equals(MostRecentLayout)
        && other.Presets.SequenceEqual(Presets);

    public override bool Equals(object? obj) => Equals(obj as WorkspaceState);

    public override int GetHashCode() => HashCode.Combine(SelectedName, Presets.Count);
}
