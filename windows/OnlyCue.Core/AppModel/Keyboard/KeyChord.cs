using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlyCue.Core.AppModel.Keyboard;

/// <summary>
/// The four modifiers a <see cref="KeyChord"/> models. Named after the macOS
/// keys so stored keymaps are portable (spec W5); on Windows
/// <see cref="Command"/> is <c>Ctrl</c>, <see cref="Option"/> is <c>Alt</c>,
/// <see cref="Shift"/> stays, and <see cref="Control"/> (macOS ⌃, which no
/// default binding uses) is the <c>Win</c> key. Mirrors Swift
/// <c>KeyChord.Modifier</c>.
/// </summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Command = 1,
    Shift = 2,
    Option = 4,
    Control = 8
}

/// <summary>A key + modifiers in the shape a WinUI <c>KeyboardAccelerator</c>
/// takes: a <c>VirtualKey</c> code and <c>VirtualKeyModifiers</c> flags
/// (Control = 1, Menu = 2, Shift = 4, Windows = 8), both as plain integers so
/// Core stays platform-free.</summary>
public readonly record struct WindowsAccelerator(int VirtualKey, int Modifiers);

/// <summary>
/// A key + modifier combination, in a form that round-trips through JSON.
/// Mirrors Swift <c>KeyChord</c> (<c>OnlyCue/App/KeyChord.swift</c>).
/// </summary>
/// <remarks>
/// <see cref="Key"/> is a single character for printable keys (<c>"o"</c>,
/// <c>"="</c>, <c>"1"</c>), or one of <see cref="SpecialKeyNames"/> for
/// non-printable keys (<c>"leftArrow"</c>, <c>"space"</c>, …). Comparison is
/// case-sensitive on the raw character; modifiers are a set, so their JSON order
/// is irrelevant. The on-disk shape is Swift's:
/// <c>{"key":"e","modifiers":["command","shift"]}</c>.
/// </remarks>
[JsonConverter(typeof(KeyChordJsonConverter))]
public sealed record KeyChord(string Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    // Win32 VirtualKeyModifiers bits, as WinUI's VirtualKeyModifiers enum spells them.
    private const int WinControl = 1;
    private const int WinMenu = 2;
    private const int WinShift = 4;
    private const int WinWindows = 8;

    private static readonly (string Name, int VirtualKey, string MacSymbol, string WindowsName)[] SpecialKeys =
    [
        ("leftArrow", 0x25, "←", "Left"),
        ("rightArrow", 0x27, "→", "Right"),
        ("upArrow", 0x26, "↑", "Up"),
        ("downArrow", 0x28, "↓", "Down"),
        ("space", 0x20, "␣", "Space"),
        ("return", 0x0D, "↩", "Enter"),
        ("tab", 0x09, "⇥", "Tab"),
        ("escape", 0x1B, "⎋", "Esc"),
        // The Mac "delete" key is the one Windows calls Backspace.
        ("delete", 0x08, "⌫", "Backspace"),
        ("pageUp", 0x21, "⇞", "PgUp"),
        ("pageDown", 0x22, "⇟", "PgDn"),
        ("home", 0x24, "↖", "Home"),
        ("end", 0x23, "↘", "End")
    ];

    /// <summary>The characters SwiftUI's special <c>KeyEquivalent</c>s carry
    /// (AppKit's function-key private-use scalars plus the control characters),
    /// so a character captured on either platform resolves to the same name.</summary>
    private static readonly Dictionary<char, string> SpecialKeyCharacters = new()
    {
        [''] = "leftArrow",
        [''] = "rightArrow",
        [''] = "upArrow",
        [''] = "downArrow",
        [' '] = "space",
        ['\r'] = "return",
        ['\t'] = "tab",
        ['\u001B'] = "escape",
        ['\u0008'] = "delete",
        ['\u007F'] = "delete",
        [''] = "pageUp",
        [''] = "pageDown",
        [''] = "home",
        [''] = "end"
    };

    /// <summary>Printable keys by Win32 virtual-key code. The OEM codes follow
    /// the US layout, which is what <c>VirtualKey</c> reports them as; letters,
    /// digits and the numpad are layout-independent.</summary>
    private static readonly (int VirtualKey, char Character)[] PrintableKeys = BuildPrintableKeys();

    /// <summary>JSON names for the non-printable keys the app uses, sorted.</summary>
    public static IReadOnlyList<string> SpecialKeyNames { get; } =
        SpecialKeys.Select(special => special.Name).Order(StringComparer.Ordinal).ToArray();

    // MARK: - Building from a key event

    /// <summary>
    /// Builds a chord from a captured key, or <c>null</c> when it can't be bound
    /// (a private-use or control character with no special-key meaning). Letter
    /// keys are lower-cased — case is carried by <see cref="KeyModifiers.Shift"/>.
    /// Mirrors Swift <c>KeyChord.from(keyEquivalent:modifiers:)</c>.
    /// </summary>
    /// <param name="keyEquivalent">A special-key name (<c>"leftArrow"</c>) or a
    /// single character, as typed or as AppKit reports it.</param>
    public static KeyChord? From(string keyEquivalent, KeyModifiers modifiers)
    {
        var mods = modifiers & AllModifiers;
        if (SpecialKeys.Any(special => special.Name == keyEquivalent))
        {
            return new KeyChord(keyEquivalent, mods);
        }

        if (keyEquivalent.Length != 1)
        {
            return null;
        }

        var character = keyEquivalent[0];
        if (SpecialKeyCharacters.TryGetValue(character, out var name))
        {
            return new KeyChord(name, mods);
        }

        if (!(char.IsLetter(character) || char.IsNumber(character) || char.IsPunctuation(character)
              || char.IsSymbol(character)))
        {
            return null;
        }

        return new KeyChord(keyEquivalent.ToLowerInvariant(), mods);
    }

    /// <summary>Builds a chord from a Win32 virtual-key code (WinUI
    /// <c>VirtualKey</c>), or <c>null</c> for a key the table does not model
    /// (function keys, media keys, a bare modifier).</summary>
    public static KeyChord? FromVirtualKey(int virtualKey, KeyModifiers modifiers)
    {
        var mods = modifiers & AllModifiers;
        if (SpecialKeyName(virtualKey) is { } name)
        {
            return new KeyChord(name, mods);
        }

        foreach (var (code, character) in PrintableKeys)
        {
            if (code == virtualKey)
            {
                return new KeyChord(character.ToString(), mods);
            }
        }

        return null;
    }

    /// <summary><see cref="FromVirtualKey"/> with the raw WinUI
    /// <c>VirtualKeyModifiers</c> flags; bits outside the four modelled
    /// modifiers are ignored.</summary>
    public static KeyChord? FromWindowsKey(int virtualKey, int virtualKeyModifiers) =>
        FromVirtualKey(virtualKey, ModifiersFromWindows(virtualKeyModifiers));

    /// <summary>Maps WinUI <c>VirtualKeyModifiers</c> to the macOS-named
    /// modifiers (spec W5): Ctrl → ⌘, Alt → ⌥, Shift → ⇧, Win → ⌃.</summary>
    public static KeyModifiers ModifiersFromWindows(int virtualKeyModifiers)
    {
        var result = KeyModifiers.None;
        if ((virtualKeyModifiers & WinControl) != 0)
        {
            result |= KeyModifiers.Command;
        }

        if ((virtualKeyModifiers & WinMenu) != 0)
        {
            result |= KeyModifiers.Option;
        }

        if ((virtualKeyModifiers & WinShift) != 0)
        {
            result |= KeyModifiers.Shift;
        }

        if ((virtualKeyModifiers & WinWindows) != 0)
        {
            result |= KeyModifiers.Control;
        }

        return result;
    }

    /// <summary>The reserved name for a virtual-key code that is one of the
    /// special keys (<c>leftArrow</c>, <c>space</c>, …); <c>null</c> for
    /// printable keys. Mirrors Swift <c>KeyChord.specialKeyName(for:)</c>.</summary>
    public static string? SpecialKeyName(int virtualKey)
    {
        foreach (var special in SpecialKeys)
        {
            if (special.VirtualKey == virtualKey)
            {
                return special.Name;
            }
        }

        return null;
    }

    // MARK: - Windows conversion (was the SwiftUI conversion)

    /// <summary>The accelerator for this chord, or <c>null</c> when
    /// <see cref="Key"/> is neither a special-key name nor a character on the
    /// key table. Mirrors Swift <c>KeyChord.keyboardShortcut</c>.</summary>
    public WindowsAccelerator? ToWindowsAccelerator()
    {
        int? virtualKey = null;
        foreach (var special in SpecialKeys)
        {
            if (special.Name == Key)
            {
                virtualKey = special.VirtualKey;
            }
        }

        if (virtualKey is null && Key.Length == 1)
        {
            var character = char.ToLowerInvariant(Key[0]);
            foreach (var (code, printable) in PrintableKeys)
            {
                if (printable == character)
                {
                    virtualKey = code;
                    break;
                }
            }
        }

        return virtualKey is { } vk ? new WindowsAccelerator(vk, WindowsModifiers) : null;
    }

    private int WindowsModifiers =>
        (Modifiers.HasFlag(KeyModifiers.Command) ? WinControl : 0)
        | (Modifiers.HasFlag(KeyModifiers.Option) ? WinMenu : 0)
        | (Modifiers.HasFlag(KeyModifiers.Shift) ? WinShift : 0)
        | (Modifiers.HasFlag(KeyModifiers.Control) ? WinWindows : 0);

    // MARK: - Display

    /// <summary>e.g. <c>⇧⌘E</c>, <c>⌥←</c>, <c>S</c>: the macOS spelling, with
    /// modifiers in the canonical order ⌃⌥⇧⌘. Mirrors Swift
    /// <c>KeyChord.displayString</c>.</summary>
    public string DisplayString
    {
        get
        {
            var prefix = new StringBuilder();
            if (Modifiers.HasFlag(KeyModifiers.Control))
            {
                prefix.Append('⌃');
            }

            if (Modifiers.HasFlag(KeyModifiers.Option))
            {
                prefix.Append('⌥');
            }

            if (Modifiers.HasFlag(KeyModifiers.Shift))
            {
                prefix.Append('⇧');
            }

            if (Modifiers.HasFlag(KeyModifiers.Command))
            {
                prefix.Append('⌘');
            }

            var symbol = SpecialKeys.FirstOrDefault(special => special.Name == Key).MacSymbol;
            return prefix + (symbol ?? Key.ToUpperInvariant());
        }
    }

    /// <summary>e.g. <c>Ctrl+Shift+E</c>, <c>Alt+Left</c>, <c>S</c>: the
    /// Windows spelling (spec W5), modifiers in the order Win, Ctrl, Alt, Shift.</summary>
    public string WindowsDisplayString
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(KeyModifiers.Control))
            {
                parts.Add("Win");
            }

            if (Modifiers.HasFlag(KeyModifiers.Command))
            {
                parts.Add("Ctrl");
            }

            if (Modifiers.HasFlag(KeyModifiers.Option))
            {
                parts.Add("Alt");
            }

            if (Modifiers.HasFlag(KeyModifiers.Shift))
            {
                parts.Add("Shift");
            }

            var name = SpecialKeys.FirstOrDefault(special => special.Name == Key).WindowsName;
            parts.Add(name ?? Key.ToUpperInvariant());
            return string.Join('+', parts);
        }
    }

    // MARK: - JSON

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <exception cref="JsonException">Malformed JSON or an unknown modifier
    /// name — Swift's decoder rejects both.</exception>
    public static KeyChord FromJson(string json) =>
        JsonSerializer.Deserialize<KeyChord>(json) ?? throw new JsonException("null key chord");

    private const KeyModifiers AllModifiers =
        KeyModifiers.Command | KeyModifiers.Shift | KeyModifiers.Option | KeyModifiers.Control;

    private static (int, char)[] BuildPrintableKeys()
    {
        var keys = new List<(int, char)>();
        for (var digit = 0; digit <= 9; digit++)
        {
            keys.Add((0x30 + digit, (char)('0' + digit)));
        }

        for (var letter = 0; letter < 26; letter++)
        {
            keys.Add((0x41 + letter, (char)('a' + letter)));
        }

        keys.AddRange(
        [
            (0xBA, ';'), (0xBB, '='), (0xBC, ','), (0xBD, '-'), (0xBE, '.'), (0xBF, '/'),
            (0xC0, '`'), (0xDB, '['), (0xDC, '\\'), (0xDD, ']'), (0xDE, '\'')
        ]);

        // Numpad last, so the reverse lookup in ToWindowsAccelerator prefers the
        // main keyboard's key for the same character.
        for (var digit = 0; digit <= 9; digit++)
        {
            keys.Add((0x60 + digit, (char)('0' + digit)));
        }

        keys.AddRange([(0x6A, '*'), (0x6B, '+'), (0x6D, '-'), (0x6E, '.'), (0x6F, '/')]);
        return keys.ToArray();
    }
}

/// <summary>Reads and writes Swift's <c>KeyChord</c> JSON shape.</summary>
internal sealed class KeyChordJsonConverter : JsonConverter<KeyChord>
{
    private static readonly (KeyModifiers Modifier, string Name)[] ModifierNames =
    [
        (KeyModifiers.Command, "command"),
        (KeyModifiers.Shift, "shift"),
        (KeyModifiers.Option, "option"),
        (KeyModifiers.Control, "control")
    ];

    public override KeyChord Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("key", out var keyElement)
            || keyElement.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("modifiers", out var modifiersElement)
            || modifiersElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("a key chord needs a string \"key\" and a \"modifiers\" array");
        }

        var modifiers = KeyModifiers.None;
        foreach (var element in modifiersElement.EnumerateArray())
        {
            var name = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
            var match = ModifierNames.FirstOrDefault(pair => pair.Name == name);
            if (match.Name is null)
            {
                throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"unknown modifier {name}"));
            }

            modifiers |= match.Modifier;
        }

        return new KeyChord(keyElement.GetString()!, modifiers);
    }

    public override void Write(Utf8JsonWriter writer, KeyChord value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("key", value.Key);
        writer.WriteStartArray("modifiers");
        foreach (var (modifier, name) in ModifierNames)
        {
            if (value.Modifiers.HasFlag(modifier))
            {
                writer.WriteStringValue(name);
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
