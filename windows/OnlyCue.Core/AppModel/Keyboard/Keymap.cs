using System.Text;
using System.Text.Json;

namespace OnlyCue.Core.AppModel.Keyboard;

/// <summary>
/// The user's keyboard map: one <see cref="KeyChord"/> per
/// <see cref="KeymapAction"/>. Mirrors Swift <c>Keymap</c>
/// (<c>OnlyCue/App/Keymap.swift</c>).
/// </summary>
/// <remarks>
/// <para>Always <b>total</b>: decoding backfills any action missing from the
/// stored data from <see cref="DefaultBindings"/> and drops stored keys that are
/// not a known action. Corrupt or absent data yields <see cref="Default"/>.</para>
/// <para>Swift's <c>Keymap</c> is a value type. This is a class, so
/// <see cref="Default"/> hands out a fresh copy every time and
/// <see cref="Clone"/> exists for callers that need to fork one.</para>
/// </remarks>
public sealed class Keymap : IEquatable<Keymap>
{
    private const KeyModifiers Cmd = KeyModifiers.Command;
    private const KeyModifiers CmdShift = KeyModifiers.Command | KeyModifiers.Shift;

    private readonly Dictionary<KeymapAction, KeyChord> _bindings;

    /// <summary>Builds a total map: any action absent from
    /// <paramref name="bindings"/> takes its default.</summary>
    public Keymap(IReadOnlyDictionary<KeymapAction, KeyChord> bindings)
    {
        _bindings = new Dictionary<KeymapAction, KeyChord>(DefaultBindings);
        foreach (var (action, chord) in bindings)
        {
            _bindings[action] = chord;
        }
    }

    /// <summary>A fresh copy of the factory map.</summary>
    public static Keymap Default => new(DefaultBindings);

    public IReadOnlyDictionary<KeymapAction, KeyChord> Bindings => _bindings;

    public Keymap Clone() => new(_bindings);

    // MARK: - Queries

    public KeyChord ChordFor(KeymapAction action) =>
        _bindings.TryGetValue(action, out var chord)
            ? chord
            : DefaultBindings.TryGetValue(action, out var fallback) ? fallback : new KeyChord(action.RawValue());

    /// <summary>Chords bound to more than one action; empty when the map is
    /// conflict-free. Each list is in <see cref="KeymapActions.All"/> order.</summary>
    public IReadOnlyDictionary<KeyChord, IReadOnlyList<KeymapAction>> Conflicts() =>
        KeymapActions.All
            .Where(_bindings.ContainsKey)
            .GroupBy(action => _bindings[action])
            .Where(group => group.Count() > 1)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<KeymapAction>)group.ToList());

    /// <summary>Actions already bound to <paramref name="chord"/>, other than
    /// <paramref name="excluding"/> — what rebinding that action would collide
    /// with.</summary>
    public IReadOnlyList<KeymapAction> ActionsConflicting(KeyChord chord, KeymapAction excluding) =>
        KeymapActions.All
            .Where(action => action != excluding && _bindings.TryGetValue(action, out var bound) && bound == chord)
            .ToList();

    // MARK: - Mutation

    public void Rebind(KeymapAction action, KeyChord chord) => _bindings[action] = chord;

    public void ResetToDefault(KeymapAction action) => _bindings[action] = DefaultBindings[action];

    public void ResetAll()
    {
        _bindings.Clear();
        foreach (var (action, chord) in DefaultBindings)
        {
            _bindings[action] = chord;
        }
    }

    // MARK: - Persistence

    /// <summary>Lenient decode: <c>null</c>, corrupt and partial data all
    /// resolve to a total keymap. As in Swift, any value that is not a valid
    /// chord — even under an unknown key — rejects the whole document.</summary>
    public static Keymap Decode(string? json)
    {
        if (json is null)
        {
            return Default;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var bindings = new Dictionary<KeymapAction, KeyChord>();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var chord = property.Value.Deserialize<KeyChord>()
                            ?? throw new JsonException("null chord");
                if (KeymapActions.Parse(property.Name) is { } action)
                {
                    bindings[action] = chord;
                }
            }

            return new Keymap(bindings);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    /// <summary>UTF-8 overload of <see cref="Decode(string?)"/>.</summary>
    public static Keymap Decode(byte[]? data)
    {
        if (data is null)
        {
            return Default;
        }

        try
        {
            return Decode(new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data));
        }
        catch (DecoderFallbackException)
        {
            return Default;
        }
    }

    /// <summary>A plain <c>{actionRawValue: KeyChord}</c> object with sorted
    /// keys — the Swift <c>encoded()</c> shape.</summary>
    public string Encode()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (action, chord) in _bindings.OrderBy(pair => pair.Key.RawValue(), StringComparer.Ordinal))
            {
                writer.WritePropertyName(action.RawValue());
                JsonSerializer.Serialize(writer, chord);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // MARK: - Equality

    public bool Equals(Keymap? other) =>
        other is not null
        && other._bindings.Count == _bindings.Count
        && _bindings.All(pair => other._bindings.TryGetValue(pair.Key, out var chord) && chord == pair.Value);

    public override bool Equals(object? obj) => Equals(obj as Keymap);

    public override int GetHashCode()
    {
        var hash = 0;
        foreach (var (action, chord) in _bindings)
        {
            hash ^= HashCode.Combine(action, chord);
        }

        return hash;
    }

    // MARK: - Defaults — mirror the menu shortcuts and the document window's
    // number-key cue creation on macOS.

    public static IReadOnlyDictionary<KeymapAction, KeyChord> DefaultBindings { get; } =
        new Dictionary<KeymapAction, KeyChord>
        {
            [KeymapAction.ImportMedia] = new("o", Cmd),
            [KeymapAction.ExportCues] = new("e", CmdShift),
            [KeymapAction.WaveformZoomIn] = new("=", Cmd),
            [KeymapAction.WaveformZoomOut] = new("-", Cmd),
            [KeymapAction.WaveformZoomReset] = new("0", Cmd),
            [KeymapAction.ToggleNotesOverlay] = new("n", CmdShift),
            [KeymapAction.ToggleTimelineBreakdown] = new("b", CmdShift),
            [KeymapAction.ToggleTempoGrid] = new("g", CmdShift),
            [KeymapAction.TogglePauseAtEachCue] = new("p", CmdShift),
            [KeymapAction.SnapSelectedCueToPlayhead] = new("s"),
            [KeymapAction.SnapSelectedCuesToBeat] = new("s", KeyModifiers.Option),
            [KeymapAction.SnapSelectedCuesToBar] = new("s", KeyModifiers.Option | KeyModifiers.Shift),
            [KeymapAction.DuplicateCueAtPlayhead] = new("d", Cmd),
            [KeymapAction.NudgeSelectedCueBack] = new("leftArrow", KeyModifiers.Option),
            [KeymapAction.NudgeSelectedCueForward] = new("rightArrow", KeyModifiers.Option),
            [KeymapAction.PlayPause] = new("space"),
            [KeymapAction.JumpBack] = new("leftArrow"),
            [KeymapAction.JumpForward] = new("rightArrow"),
            [KeymapAction.StepPrevCue] = new("upArrow"),
            [KeymapAction.StepNextCue] = new("downArrow"),
            [KeymapAction.PlaybackRateUp] = new("]"),
            [KeymapAction.PlaybackRateDown] = new("["),
            [KeymapAction.PlaybackRateReset] = new("\\"),
            [KeymapAction.AddCue] = new("m"),
            [KeymapAction.AddCueOfType0] = new("0"),
            [KeymapAction.AddCueOfType1] = new("1"),
            [KeymapAction.AddCueOfType2] = new("2"),
            [KeymapAction.AddCueOfType3] = new("3"),
            [KeymapAction.AddCueOfType4] = new("4"),
            [KeymapAction.AddCueOfType5] = new("5"),
            [KeymapAction.AddCueOfType6] = new("6"),
            [KeymapAction.AddCueOfType7] = new("7"),
            [KeymapAction.AddCueOfType8] = new("8"),
            [KeymapAction.AddCueOfType9] = new("9"),
            // External control — bindable from MIDI (#699); present so the map stays total.
            [KeymapAction.Go] = new("return"),
            [KeymapAction.Stop] = new("escape")
        };
}
