using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.AppModel.Workspace;

/// <summary>
/// App-level workspace preset storage. Mirrors Swift
/// <c>WorkspaceLayoutStore</c> (<c>OnlyCue/App/WorkspaceLayoutStore.swift</c>).
/// </summary>
/// <remarks>
/// Layout is the person's habit, not the work's content, so it lives in the
/// settings store and never in <c>ProjectModel</c> — storing it in the document
/// would dirty the file, enter the undo stack and require a schema bump. Every
/// mutation goes through one equality guard, so a no-op never re-persists.
/// </remarks>
public sealed class WorkspaceLayoutStore
{
    public const string StorageKey = "workspaceLayout.v1";

    private readonly ISettingsStore _settings;

    public WorkspaceLayoutStore(ISettingsStore settings)
    {
        _settings = settings;
        State = Decode(settings.GetString(StorageKey));
    }

    /// <summary>Raised after the state changed (Swift <c>@Published</c>).</summary>
    public event EventHandler? Changed;

    public WorkspaceState State { get; private set; }

    /// <summary>The preset currently selected, or <c>null</c> when the live
    /// layout has diverged from every preset (or none was ever chosen).</summary>
    public WorkspaceLayout? SelectedPreset =>
        State.SelectedName is { } name ? State.Presets.FirstOrDefault(preset => preset.Name == name) : null;

    // MARK: - Mutations

    /// <summary>Adds <paramref name="layout"/> (replacing any preset of the same
    /// name) and selects it.</summary>
    public void Save(WorkspaceLayout layout)
    {
        var presets = State.Presets.ToList();
        var index = presets.FindIndex(preset => preset.Name == layout.Name);
        if (index >= 0)
        {
            presets[index] = layout;
        }
        else
        {
            presets.Add(layout);
        }

        Apply(new WorkspaceState(presets, layout.Name, layout));
    }

    /// <summary>Replaces an existing preset's contents in place, keeping its
    /// position and name. Refused for the built-in Default.</summary>
    public void Overwrite(string name, WorkspaceLayout layout)
    {
        if (name == WorkspaceLayout.DefaultName)
        {
            return;
        }

        var presets = State.Presets.ToList();
        var index = presets.FindIndex(preset => preset.Name == name);
        if (index < 0)
        {
            return;
        }

        var replacement = layout.WithName(name);
        presets[index] = replacement;
        Apply(new WorkspaceState(presets, name, replacement));
    }

    /// <summary>Refused for the built-in Default and for a name already in use.</summary>
    public void Rename(string name, string newName)
    {
        if (name == WorkspaceLayout.DefaultName)
        {
            return;
        }

        var trimmed = newName.Trim();
        if (trimmed.Length == 0 || trimmed == WorkspaceLayout.DefaultName
            || State.Presets.Any(preset => preset.Name == trimmed))
        {
            return;
        }

        var presets = State.Presets.ToList();
        var index = presets.FindIndex(preset => preset.Name == name);
        if (index < 0)
        {
            return;
        }

        presets[index] = presets[index].WithName(trimmed);
        var selected = State.SelectedName == name ? trimmed : State.SelectedName;
        Apply(new WorkspaceState(presets, selected, State.MostRecentLayout));
    }

    /// <summary>Refused for the built-in Default.</summary>
    public void Delete(string name)
    {
        if (name == WorkspaceLayout.DefaultName)
        {
            return;
        }

        var presets = State.Presets.Where(preset => preset.Name != name).ToList();
        var selected = State.SelectedName == name ? null : State.SelectedName;
        Apply(new WorkspaceState(presets, selected, State.MostRecentLayout));
    }

    public void Select(string? name) => Apply(State.WithSelectedName(name));

    /// <summary>Records the frontmost window's current arrangement. Deliberately
    /// leaves the presets alone — a preset is a snapshot.</summary>
    public void RecordLiveLayout(WorkspaceLayout layout) => Apply(State.WithMostRecentLayout(layout));

    /// <summary>Selects the built-in Default arrangement. Saved presets stay:
    /// removing one is <see cref="Delete"/>'s job (#894).</summary>
    public void ResetToDefault() =>
        Apply(new WorkspaceState(State.Presets, WorkspaceLayout.DefaultName, WorkspaceLayout.Default));

    public void Reload()
    {
        State = Decode(_settings.GetString(StorageKey));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // MARK: - Persistence

    private void Apply(WorkspaceState next)
    {
        if (next.Equals(State))
        {
            return;
        }

        State = next;
        _settings.SetString(StorageKey, JsonSerializer.Serialize(State));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lenient decode: absent or corrupt data is the default state, and
    /// the built-in Default is guaranteed present and first even if an older
    /// build or a hand edit dropped it.</summary>
    public static WorkspaceState Decode(string? json)
    {
        if (json is null)
        {
            return WorkspaceState.Default;
        }

        WorkspaceState? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<WorkspaceState>(json);
        }
        catch (JsonException)
        {
            return WorkspaceState.Default;
        }

        if (decoded?.Presets is null || decoded.MostRecentLayout is null || decoded.Presets.Any(preset => preset is null))
        {
            return WorkspaceState.Default;
        }

        var presets = decoded.Presets.Where(preset => preset.Name != WorkspaceLayout.DefaultName).ToList();
        presets.Insert(0, WorkspaceLayout.Default);
        return decoded.WithPresets(presets);
    }
}
