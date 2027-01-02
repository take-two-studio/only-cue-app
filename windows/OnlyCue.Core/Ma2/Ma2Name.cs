using System.Globalization;
using System.Text;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// The names a push may send: only characters that grandMA2 accepts and can show, as
/// tested on onPC (#908; the table is in
/// <c>docs/superpowers/specs/2026-07-20-ma2-push-ux-refinements-design.md</c>, Item 2).
/// Mirrors Swift <c>MA2Name</c> (<c>OnlyCue/MA2/MA2Name.swift</c>).
/// </summary>
public static class Ma2Name
{
    /// <summary>End the command early (Error #3).</summary>
    private const string NotInCommands = "\\^|";

    /// <summary>Also rejected by <c>Label</c> (Error #13).</summary>
    private const string NotInLabels = NotInCommands + "!$&,;?[]{}~";

    /// <summary>Also not in file names, for Windows or for the console's <c>Import</c> (Error #42).</summary>
    private const string NotInFileNames = NotInLabels + "*<>`";

    /// <summary>The sequence name derived from a song's name (#686), or
    /// <c>OnlyCue &lt;slot&gt;</c> when nothing usable is left, as with an all-Chinese name.</summary>
    public static string Sanitize(string raw, int fallbackSlot) => FromSong(raw) ?? Fallback(fallbackSlot);

    /// <summary>What is left of a song's name, or <c>null</c>. Without accents, as the golden
    /// vectors have it, unless that leaves nothing, as with an all-Cyrillic name.</summary>
    public static string? FromSong(string raw) => FromAscii(raw) ?? Typed(raw);

    private static string? FromAscii(string raw) => Clean(raw, NotInLabels, keepAccents: false);


    /// <summary>What is left of a name the user typed, or <c>null</c>.</summary>
    public static string? Typed(string? raw) => Clean(raw ?? string.Empty, NotInLabels, keepAccents: true);

    /// <summary>The same, but <c>null</c> also for the default. That one follows the song and
    /// the slot, so it is not to be saved.</summary>
    public static string? Typed(string? raw, string songName, int slot) =>
        Typed(raw) is { } name && name != Sanitize(songName, slot) ? name : null;

    /// <summary>The typed part of a saved name. For a song without ASCII letters, 0.32 saved
    /// <c>OnlyCue &lt;slot&gt;</c> as if it had been typed, and kept it when the slot changed.</summary>
    public static string? Saved(string? saved, string songName, int slot) =>
        Typed(saved, songName, slot) is { } name && (!IsFallback(name) || FromAscii(songName) is not null) ? name : null;

    /// <summary>The name a push sends for a song: the typed one when usable, else the
    /// song's own.</summary>
    public static string SequenceName(string? typed, string songName, int slot) =>
        Typed(typed) ?? Sanitize(songName, slot);

    /// <summary>The plugin is also a pair of files, which the console imports by name. It
    /// refuses accents there. The slot keeps songs apart whose names end up the same.</summary>
    public static string PluginName(string sequenceName, int slot)
    {
        var name = Clean(sequenceName, NotInFileNames, keepAccents: false);
        return name is null || name == Fallback(slot) ? Fallback(slot) : $"{name} {slot.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>A cue name. Empty when nothing usable is left: the console then shows
    /// <c>Cue &lt;n&gt;</c>, where Chinese would be a blank.</summary>
    public static string CueText(string raw) => Clean(raw, NotInCommands, keepAccents: true) ?? string.Empty;

    /// <summary>A cue's notes, line by line.</summary>
    public static string Note(string raw) => string.Join(
        '\n', raw.Split(['\r', '\n']).Select(CueText).Where(line => line.Length > 0));

    private static string Fallback(int slot) => $"OnlyCue {slot.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The default of any slot.</summary>
    private static bool IsFallback(string name) =>
        int.TryParse(name.Split(' ')[^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var slot) && name == Fallback(slot);

    /// <summary>Removes what the console shows as blank, turns <paramref name="rejected"/>
    /// characters into spaces and collapses those. If that leaves only punctuation, such as
    /// the brackets around a Chinese word or the × between two, nothing is left: <c>null</c>.</summary>
    /// <remarks>Works on scalars, as Swift does, so an emoji is dropped whole.</remarks>
    private static string? Clean(string raw, string rejected, bool keepAccents)
    {
        var kept = new StringBuilder(raw.Length);
        var changed = false;
        var readable = false;
        foreach (var rune in (keepAccents ? Composed(raw) : raw).EnumerateRunes())
        {
            char? character = rune.Value switch
            {
                '‘' or '’' or '´' => '\'',
                '–' or '—' or '−' or '～' or '〜' => '-',
                '×' => 'x',
                '"' or '“' or '”' => null,
                > 0x20 and < 0x7F when !rejected.Contains((char)rune.Value, StringComparison.Ordinal) => (char)rune.Value,
                _ when Rune.IsControl(rune) && !Rune.IsWhiteSpace(rune) => null,
                _ when keepAccents && Shown(rune) is { } letter => letter,
                _ when rune.IsAscii || Rune.IsWhiteSpace(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune) => ' ',
                _ => null
            };
            changed |= character is null || (character == ' ' && !Rune.IsWhiteSpace(rune));
            readable |= rune.Value != '×' && character is { } kind && char.IsLetterOrDigit(kind);
            if (character is { } shown)
            {
                kept.Append(shown);
            }
        }

        var name = string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 || (changed && !readable) ? null : name;
    }

    /// <summary>Accents joined to their letters. Broken surrogates and U+FFFE, which cannot be
    /// normalised, become U+FFFD.</summary>
    private static string Composed(string raw) => string.Concat(raw.EnumerateRunes().Select(rune => rune.ToString()))
        .Replace('\ufffe', '\ufffd').Normalize(NormalizationForm.FormC);

    /// <summary>The character if onPC shows it, else the letter without its accent, else
    /// <c>null</c>.</summary>
    private static char? Shown(Rune rune)
    {
        if (IsShown(rune.Value))
        {
            return (char)rune.Value;
        }

        var plain = rune.ToString().Normalize(NormalizationForm.FormD)[0];
        return char.IsAsciiLetter(plain) || (char.IsLetter(plain) && IsShown(plain)) ? plain : null;
    }

    /// <summary>The characters beyond ASCII that the font of onPC 3.9.63 has.</summary>
    private static bool IsShown(int character) => character switch
    {
        0xCC or 0xD0 or 0xD2 or 0xD7 or 0xDD or 0xDE or 0xF0 or 0xF7 or 0xFD or 0xFE or 0x387 or 0x38B or 0x38D or 0x3A2 or 0x450 => false,
        >= 0xC0 and <= 0xFF => true,
        >= 0x386 and <= 0x3CE => true, // Greek
        >= 0x401 and <= 0x45F or 0x490 or 0x491 => true, // Cyrillic
        _ => character <= char.MaxValue && "¡§©ª«°±²³µº»¿ĄąĆćĐđĘęŁłŃńŒœŚśŸŹźŻż".Contains((char)character, StringComparison.Ordinal)
    };
}
