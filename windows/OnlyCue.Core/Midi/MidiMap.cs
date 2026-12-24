using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Midi;

/// <summary>
/// The user's MIDI bindings: one <see cref="MidiAction"/> per physical control.
/// Re-learning a control reassigns it; two controls may map to the same action.
/// Absent or corrupt data → empty map. Mirrors Swift <c>MIDIMap</c>
/// (<c>OnlyCue/MIDI/MIDIMap.swift</c>).
/// </summary>
/// <remarks>
/// On disk it is a flat <c>{controlToken: actionToken}</c> JSON object with
/// sorted keys; unknown or unparseable entries are dropped on decode. Swift's map
/// is a value type, so <see cref="Default"/> hands out a fresh instance each time
/// and equality is by content.
/// </remarks>
public sealed class MidiMap : IEquatable<MidiMap>
{
    private readonly Dictionary<MidiControlId, MidiAction> _bindings;

    public MidiMap(IReadOnlyDictionary<MidiControlId, MidiAction> bindings)
    {
        _bindings = new Dictionary<MidiControlId, MidiAction>(bindings);
    }

    /// <summary>A fresh, empty map.</summary>
    public static MidiMap Default => new(new Dictionary<MidiControlId, MidiAction>());

    public IReadOnlyDictionary<MidiControlId, MidiAction> Bindings => _bindings;

    public MidiAction? ActionFor(MidiControlId control) => _bindings.GetValueOrDefault(control);

    /// <summary>Controls currently bound to <paramref name="action"/>, in no
    /// particular order.</summary>
    public IReadOnlyList<MidiControlId> ControlsFor(MidiAction action) =>
        _bindings.Where(pair => pair.Value == action).Select(pair => pair.Key).ToList();

    public void Learn(MidiControlId control, MidiAction action) => _bindings[control] = action;

    public void Clear(MidiControlId control) => _bindings.Remove(control);

    public MidiMap Copy() => new(_bindings);

    public static MidiMap Decode(byte[]? data)
    {
        if (data is null)
        {
            return Default;
        }

        Dictionary<string, string>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<string, string>>(data);
        }
        catch (JsonException)
        {
            return Default;
        }

        if (stored is null)
        {
            return Default;
        }

        var bindings = new Dictionary<MidiControlId, MidiAction>();
        foreach (var (controlToken, actionToken) in stored)
        {
            if (MidiControlId.FromToken(controlToken) is { } control && MidiAction.FromToken(actionToken) is { } action)
            {
                bindings[control] = action;
            }
        }

        return new MidiMap(bindings);
    }

    /// <summary>The flat token object with ordinally sorted keys, as Swift's
    /// <c>JSONEncoder</c> with <c>.sortedKeys</c> writes it.</summary>
    public byte[] Encoded()
    {
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (control, action) in _bindings)
        {
            sorted[control.Token] = action.Token;
        }

        return JsonSerializer.SerializeToUtf8Bytes(sorted);
    }

    public bool Equals(MidiMap? other) =>
        other is not null
        && other._bindings.Count == _bindings.Count
        && _bindings.All(pair => other._bindings.TryGetValue(pair.Key, out var action) && action == pair.Value);

    public override bool Equals(object? obj) => Equals(obj as MidiMap);

    public override int GetHashCode() => _bindings.Count;
}

/// <summary>
/// Single source of truth for the user's MIDI bindings and the chosen input
/// device, persisted under <c>midiMap.v1</c> / <c>midiInput.v1</c>. Corrupt or
/// absent data → empty map / no device. Mirrors Swift <c>MIDIMapStore</c>
/// (<c>OnlyCue/App/MIDIMapStore.swift</c>).
/// </summary>
/// <remarks>The map is stored as <c>Data</c> (the JSON bytes), exactly as the
/// Swift store writes it to <c>UserDefaults</c>; the device id as a string.</remarks>
public sealed class MidiMapStore
{
    public const string StorageKey = "midiMap.v1";
    public const string InputKey = "midiInput.v1";

    private readonly ISettingsStore _defaults;

    public MidiMapStore(ISettingsStore defaults)
    {
        _defaults = defaults;
        Map = MidiMap.Decode(defaults.GetData(StorageKey));
        SelectedInputUid = defaults.GetString(InputKey);
    }

    /// <summary>Raised after the map or the selected input changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The live map. Treat as read-only; mutate through the store.</summary>
    public MidiMap Map { get; private set; }

    public string? SelectedInputUid { get; private set; }

    public void Learn(MidiControlId control, MidiAction action)
    {
        Map.Learn(control, action);
        Persist();
    }

    public void Clear(MidiControlId control)
    {
        Map.Clear(control);
        Persist();
    }

    public void ResetAll()
    {
        Map = MidiMap.Default;
        Persist();
    }

    public void SelectInput(string? uid)
    {
        SelectedInputUid = uid;
        if (uid is not null)
        {
            _defaults.SetString(InputKey, uid);
        }
        else
        {
            _defaults.Remove(InputKey);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-reads from the settings store.</summary>
    public void Reload()
    {
        Map = MidiMap.Decode(_defaults.GetData(StorageKey));
        SelectedInputUid = _defaults.GetString(InputKey);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        _defaults.SetData(StorageKey, Map.Encoded());
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
