namespace OnlyCue.Core.Document;

/// <summary>
/// The eight-colour palette shared by new cue types and the media colour tag
/// (#782). Mirrors Swift <c>CuePointType.namedDefaultPalette</c> /
/// <c>defaultPalette</c> / <c>paletteName(forHex:)</c>
/// (<c>OnlyCue/Document/CuePointType+DefaultPalette.swift</c>).
/// </summary>
/// <remarks>
/// The names are not decoration: a colour tag with no name is unusable without
/// colour vision. They are the English source strings; the UI localises them
/// through its resource files keyed by that text (spec W6).
/// </remarks>
public static class CuePointTypePalette
{
    public static IReadOnlyList<(string Hex, string Name)> NamedDefaultPalette { get; } =
    [
        ("#FF6B6B", "Red"),
        ("#FFA94D", "Orange"),
        ("#FFD93D", "Yellow"),
        ("#6BCB77", "Green"),
        ("#4ECDC4", "Teal"),
        ("#4D96FF", "Blue"),
        ("#9D7EE0", "Purple"),
        ("#FF6FB5", "Pink")
    ];

    /// <summary>Cycled when the user adds a new type; offered by the colour tag picker.</summary>
    public static IReadOnlyList<string> DefaultPalette { get; } = NamedDefaultPalette.Select(entry => entry.Hex).ToList();

    /// <summary>The palette name for a stored hex, or <c>null</c> when it is not
    /// one of the eight (a hand-edited <c>.cuelist</c>). Callers must degrade
    /// rather than invent a name.</summary>
    public static string? PaletteName(string hex)
    {
        foreach (var (entryHex, name) in NamedDefaultPalette)
        {
            if (entryHex == hex)
            {
                return name;
            }
        }

        return null;
    }
}
