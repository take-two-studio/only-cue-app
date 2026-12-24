using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Document;

/// <summary>Where the notes overlay sits. Persisted by raw value
/// (<c>"top"</c> / <c>"center"</c> / <c>"bottom"</c>).</summary>
public enum NotesOverlayPosition
{
    Top,
    Center,
    Bottom
}

/// <summary>
/// Customisable appearance of the notes overlay. Mirrors Swift
/// <c>NotesOverlayPreferences</c> (<c>OnlyCue/Document/NotesOverlayPreferences.swift</c>),
/// including its JSON blob — one key, one source of truth, one Restore Defaults.
/// </summary>
/// <remarks>
/// A record, so equality is by value like the Swift struct. The font scale is
/// clamped to <see cref="FontScaleMinimum"/>…<see cref="FontScaleMaximum"/> on
/// every construction and decode, as Swift's two initialisers do.
/// </remarks>
public sealed record NotesOverlayPreferences
{
    public const double FontScaleMinimum = 0.75;
    public const double FontScaleMaximum = 3.0;

    /// <summary>The macOS <c>@AppStorage</c> key, kept so a settings import is a copy (W4).</summary>
    public const string StorageKey = "notesOverlayPreferences";

    private readonly double _fontScale;

    public NotesOverlayPreferences(
        NotesOverlayPosition position,
        double fontScale,
        string textColorHex,
        string? backgroundColorHex,
        bool showCueIdPrefix)
    {
        Position = position;
        FontScale = fontScale;
        TextColorHex = textColorHex;
        BackgroundColorHex = backgroundColorHex;
        ShowCueIdPrefix = showCueIdPrefix;
    }

    /// <summary>The look the overlay shipped with in PR #72: bottom, 1.0×,
    /// white text, the material background (<c>null</c>), no cue-ID prefix.</summary>
    public static NotesOverlayPreferences Default { get; } =
        new(NotesOverlayPosition.Bottom, 1.0, "#FFFFFF", null, false);

    public NotesOverlayPosition Position { get; init; }

    public double FontScale
    {
        get => _fontScale;
        init => _fontScale = Math.Min(Math.Max(value, FontScaleMinimum), FontScaleMaximum);
    }

    public string TextColorHex { get; init; }

    /// <summary><c>null</c> = the translucent material, not a solid colour.</summary>
    public string? BackgroundColorHex { get; init; }

    public bool ShowCueIdPrefix { get; init; }

    /// <summary>The JSON blob Swift's <c>JSONEncoder</c> writes for this value.</summary>
    public byte[] Encoded
    {
        get
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("position", RawValue(Position));
                writer.WriteNumber("fontScale", FontScale);
                writer.WriteString("textColorHex", TextColorHex);
                if (BackgroundColorHex is { } background)
                {
                    writer.WriteString("backgroundColorHex", background);
                }

                writer.WriteBoolean("showCueIDPrefix", ShowCueIdPrefix);
                writer.WriteEndObject();
            }

            return stream.ToArray();
        }
    }

    /// <summary>Decodes a stored blob, or <c>null</c> when it is not one —
    /// Swift's throwing <c>JSONDecoder</c> path.</summary>
    public static NotesOverlayPreferences? TryDecode(byte[] data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("position", out var position)
                || ParsePosition(position) is not { } parsedPosition
                || !root.TryGetProperty("fontScale", out var fontScale)
                || fontScale.ValueKind != JsonValueKind.Number
                || !root.TryGetProperty("textColorHex", out var textColor)
                || textColor.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("showCueIDPrefix", out var prefix)
                || prefix.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            string? background = null;
            if (root.TryGetProperty("backgroundColorHex", out var backgroundElement))
            {
                switch (backgroundElement.ValueKind)
                {
                    case JsonValueKind.Null:
                        break;
                    case JsonValueKind.String:
                        background = backgroundElement.GetString();
                        break;
                    default:
                        return null;
                }
            }

            return new NotesOverlayPreferences(
                parsedPosition,
                fontScale.GetDouble(),
                textColor.GetString()!,
                background,
                prefix.GetBoolean());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Decodes a stored blob, falling back to <see cref="Default"/> on
    /// corrupt data or schema drift so the UI always has something sensible.</summary>
    public static NotesOverlayPreferences Decode(byte[] data) => TryDecode(data) ?? Default;

    private static string RawValue(NotesOverlayPosition position) => position switch
    {
        NotesOverlayPosition.Top => "top",
        NotesOverlayPosition.Center => "center",
        _ => "bottom"
    };

    private static NotesOverlayPosition? ParsePosition(JsonElement element) =>
        element.ValueKind != JsonValueKind.String
            ? null
            : element.GetString() switch
            {
                "top" => NotesOverlayPosition.Top,
                "center" => NotesOverlayPosition.Center,
                "bottom" => NotesOverlayPosition.Bottom,
                _ => null
            };
}

/// <summary>
/// Persists <see cref="NotesOverlayPreferences"/> under its macOS key — the
/// Windows stand-in for <c>@AppStorage("notesOverlayPreferences")</c>.
/// </summary>
public sealed class NotesOverlayPreferencesStore(ISettingsStore settings)
{
    public NotesOverlayPreferences Load() =>
        settings.GetData(NotesOverlayPreferences.StorageKey) is { } data
            ? NotesOverlayPreferences.Decode(data)
            : NotesOverlayPreferences.Default;

    public void Save(NotesOverlayPreferences preferences) =>
        settings.SetData(NotesOverlayPreferences.StorageKey, preferences.Encoded);

    /// <summary>The appearance sheet's Restore Defaults.</summary>
    public void RestoreDefaults() => Save(NotesOverlayPreferences.Default);
}
