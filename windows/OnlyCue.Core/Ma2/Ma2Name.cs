using System.Globalization;
using System.Text;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// The names a push may send: only characters that grandMA2 accepts and can show, as
/// tested on onPC (#908; the table is in
/// <c>docs/superpowers/specs/2026-07-20-ma2-push-ux-refinements-design.md</c>, Item 2).
/// Swift's <c>MA2Name</c> (<c>OnlyCue/MA2/MA2Name.swift</c>) follows in #954.
/// </summary>
public static class Ma2Name
{
    /// <summary>End the command early (Error #3).</summary>
    private const string NotInCommands = "\\^|";

    /// <summary>Also rejected by <c>Label</c> (Error #13).</summary>
    private const string NotInLabels = NotInCommands + "!$&,;?[]{}~";

    /// <summary>Also not in file names, for Windows or for the console's <c>Import</c> (Error #42).</summary>
    private const string NotInFileNames = NotInLabels + "*<>`";

    /// <summary>The sequence name derived from a song's name (#686): ASCII only, or
    /// <c>OnlyCue &lt;slot&gt;</c> when nothing usable is left, as with an all-Chinese name.</summary>
    public static string Sanitize(string raw, int fallbackSlot) => FromSong(raw) ?? Fallback(fallbackSlot);

    /// <summary>What is left of a song's name, or <c>null</c>.</summary>
    public static string? FromSong(string raw) => Clean(raw, NotInLabels, keepAccents: false);

    /// <summary>What is left of a name the user typed, or <c>null</c>.</summary>
    public static string? Typed(string? raw) => Clean(raw ?? string.Empty, NotInLabels, keepAccents: true);

    /// <summary>The same, but <c>null</c> also for the default. That one follows the song and
    /// the slot, so it is not to be saved.</summary>
    public static string? Typed(string? raw, string songName, int slot) =>
        Typed(raw) is { } name && name != Sanitize(songName, slot) ? name : null;

    /// <summary>The name a push sends for a song: the typed one when usable, else the
    /// song's own.</summary>
    public static string SequenceName(string? typed, string songName, int slot) => Typed(typed) ?? Sanitize(songName, slot);

    /// <summary>The plugin is also a pair of files, which the console imports by name. It
    /// refuses accents there.</summary>
    public static string PluginName(string sequenceName, int slot) =>
        Clean(sequenceName, NotInFileNames, keepAccents: false) ?? Fallback(slot);

    /// <summary>A cue name. Empty when nothing usable is left: the console then shows
    /// <c>Cue &lt;n&gt;</c>, where Chinese would be a blank.</summary>
    public static string CueText(string raw) => Clean(raw, NotInCommands, keepAccents: true) ?? string.Empty;

    /// <summary>A cue's notes, line by line.</summary>
    public static string Note(string raw) => string.Join(
        '\n', raw.Split(['\r', '\n']).Select(CueText).Where(line => line.Length > 0));

    private static string Fallback(int slot) => $"OnlyCue {slot.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Removes what the console shows as blank, turns <paramref name="rejected"/>
    /// characters into spaces and collapses those. If that leaves only punctuation, such as
    /// the brackets around a Chinese word, nothing is left: <c>null</c>.</summary>
    /// <remarks>Works on scalars, as Swift does, so an emoji is dropped whole.</remarks>
    private static string? Clean(string raw, string rejected, bool keepAccents)
    {
        var kept = new StringBuilder(raw.Length);
        var changed = false;
        foreach (var rune in raw.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                kept.Append(' ');
            }
            else if (rune.IsAscii && rejected.Contains((char)rune.Value, StringComparison.Ordinal))
            {
                kept.Append(' ');
                changed = true;
            }
            else if (rune.Value is > 0x20 and < 0x7F and not '"' || (keepAccents && rune.Value is >= 0xC0 and <= 0xFF))
            {
                kept.Append((char)rune.Value);
            }
            else
            {
                changed = true;
            }
        }

        var name = string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 || (changed && !name.Any(char.IsLetterOrDigit)) ? null : name;
    }
}
