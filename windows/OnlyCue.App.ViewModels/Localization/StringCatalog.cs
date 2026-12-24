using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OnlyCue.App.ViewModels.Localization;

/// <summary>
/// Reads Apple's String Catalog format (<c>.xcstrings</c>). The macOS catalog
/// is embedded as-is, so English source strings are the keys on both platforms
/// and the zh-Hant translations are shared rather than copied (spec W6).
/// </summary>
/// <remarks>
/// Supports what the OnlyCue catalog uses: a <c>stringUnit</c> per language and
/// <c>plural</c> variations, with <c>%@</c>, <c>%lld</c>, <c>%d</c>, <c>%f</c>
/// and positional <c>%1$@</c> placeholders.
/// </remarks>
public sealed class StringCatalog
{
    private sealed record Entry(string? Value, IReadOnlyDictionary<string, string>? Plural);

    private readonly Dictionary<string, Dictionary<string, Entry>> _strings;

    private StringCatalog(Dictionary<string, Dictionary<string, Entry>> strings)
    {
        _strings = strings;
    }

    private static readonly Lazy<StringCatalog> LazyEmbedded = new(LoadEmbedded);

    /// <summary>The macOS <c>Localizable.xcstrings</c>, embedded at build time.</summary>
    public static StringCatalog Embedded => LazyEmbedded.Value;

    public int Count => _strings.Count;

    public static StringCatalog Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var strings = new Dictionary<string, Dictionary<string, Entry>>(StringComparer.Ordinal);
        if (!document.RootElement.TryGetProperty("strings", out var root))
        {
            return new StringCatalog(strings);
        }

        foreach (var key in root.EnumerateObject())
        {
            var languages = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            if (key.Value.TryGetProperty("localizations", out var localizations))
            {
                foreach (var language in localizations.EnumerateObject())
                {
                    languages[language.Name] = ReadEntry(language.Value);
                }
            }

            strings[key.Name] = languages;
        }

        return new StringCatalog(strings);
    }

    /// <summary>The string for <paramref name="key"/> in <paramref name="language"/>,
    /// falling back to the key (the English source) when untranslated.</summary>
    public string Get(string key, string language) => Resolve(key, language, count: null);

    /// <summary>Localizes then substitutes printf-style placeholders.</summary>
    public string Format(string language, string key, params object[] args)
    {
        var count = args.Select(AsInteger).FirstOrDefault(value => value is not null);
        return Substitute(Resolve(key, language, count), args);
    }

    private string Resolve(string key, string language, long? count)
    {
        if (!IsSourceLanguage(language)
            && _strings.TryGetValue(key, out var languages)
            && languages.TryGetValue(language, out var entry))
        {
            if (entry.Plural is { } plural && count is { } n)
            {
                var category = n == 1 ? "one" : "other";
                if (plural.TryGetValue(category, out var form) || plural.TryGetValue("other", out form))
                {
                    return form;
                }
            }

            if (!string.IsNullOrEmpty(entry.Value))
            {
                return entry.Value;
            }

            if (entry.Plural is { } fallback && fallback.TryGetValue("other", out var other))
            {
                return other;
            }
        }

        if (!IsSourceLanguage(language)
            && language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            && PlatformChromeStrings.TraditionalChinese.TryGetValue(key, out var chrome))
        {
            return chrome;
        }

        if (count is { } c && _strings.TryGetValue(key, out var source)
            && source.TryGetValue("en", out var english) && english.Plural is { } englishPlural
            && englishPlural.TryGetValue(c == 1 ? "one" : "other", out var englishForm))
        {
            return englishForm;
        }

        return key;
    }

    private static bool IsSourceLanguage(string language) =>
        language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    private static Entry ReadEntry(JsonElement element)
    {
        string? value = null;
        if (element.TryGetProperty("stringUnit", out var unit) && IsUsable(unit))
        {
            value = unit.GetProperty("value").GetString();
        }

        Dictionary<string, string>? plural = null;
        if (element.TryGetProperty("variations", out var variations)
            && variations.TryGetProperty("plural", out var forms))
        {
            plural = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var form in forms.EnumerateObject())
            {
                if (form.Value.TryGetProperty("stringUnit", out var formUnit) && IsUsable(formUnit))
                {
                    plural[form.Name] = formUnit.GetProperty("value").GetString() ?? string.Empty;
                }
            }
        }

        return new Entry(value, plural);
    }

    private static bool IsUsable(JsonElement unit) =>
        unit.TryGetProperty("value", out var value)
        && !string.IsNullOrEmpty(value.GetString())
        && (!unit.TryGetProperty("state", out var state) || state.GetString() != "new");

    private static long? AsInteger(object arg) => arg switch
    {
        int value => value,
        long value => value,
        short value => value,
        uint value => value,
        _ => null
    };

    /// <summary>printf-style substitution: <c>%@ %d %i %u %ld %lld %lu %f %.Nf</c>,
    /// positional <c>%N$…</c>, and <c>%%</c>.</summary>
    internal static string Substitute(string format, IReadOnlyList<object> args)
    {
        var output = new StringBuilder(format.Length + 16);
        var sequential = 0;
        for (var index = 0; index < format.Length; index++)
        {
            var c = format[index];
            if (c != '%' || index + 1 >= format.Length)
            {
                output.Append(c);
                continue;
            }

            if (format[index + 1] == '%')
            {
                output.Append('%');
                index++;
                continue;
            }

            var cursor = index + 1;
            int? position = null;
            var digits = cursor;
            while (digits < format.Length && char.IsAsciiDigit(format[digits]))
            {
                digits++;
            }

            if (digits > cursor && digits < format.Length && format[digits] == '$')
            {
                position = int.Parse(format.AsSpan(cursor, digits - cursor), CultureInfo.InvariantCulture) - 1;
                cursor = digits + 1;
            }

            int? precision = null;
            if (cursor < format.Length && format[cursor] == '.')
            {
                var start = ++cursor;
                while (cursor < format.Length && char.IsAsciiDigit(format[cursor]))
                {
                    cursor++;
                }

                precision = cursor > start
                    ? int.Parse(format.AsSpan(start, cursor - start), CultureInfo.InvariantCulture)
                    : 0;
            }

            while (cursor < format.Length && format[cursor] is 'l' or 'h' or 'q' or 'z')
            {
                cursor++;
            }

            if (cursor >= format.Length || format[cursor] is not ('@' or 'd' or 'i' or 'u' or 'f' or 's'))
            {
                output.Append(c);
                continue;
            }

            var argIndex = position ?? sequential++;
            var arg = argIndex >= 0 && argIndex < args.Count ? args[argIndex] : string.Empty;
            output.Append(format[cursor] == 'f' && arg is IFormattable number
                ? number.ToString("F" + (precision ?? 6).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                : Convert.ToString(arg, CultureInfo.InvariantCulture));
            index = cursor;
        }

        return output.ToString();
    }

    private static StringCatalog LoadEmbedded()
    {
        using var stream = typeof(StringCatalog).Assembly.GetManifestResourceStream("Localizable.xcstrings");
        if (stream is null)
        {
            return new StringCatalog(new Dictionary<string, Dictionary<string, Entry>>());
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }
}

/// <summary>App-wide localization entry point. <see cref="Language"/> is set
/// once at launch from the Language preference (macOS relaunches on change;
/// so does Windows).</summary>
public static class L
{
    public static string Language { get; set; } = "en";

    public static StringCatalog Catalog { get; set; } = StringCatalog.Embedded;

    /// <summary>Localized string for an English source key.</summary>
    public static string T(string key) => Catalog.Get(key, Language);

    /// <summary>Localized, printf-formatted string for an English source key.</summary>
    public static string F(string key, params object[] args) => Catalog.Format(Language, key, args);
}
