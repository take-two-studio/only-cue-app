using System.Globalization;
using System.Text.Json;

namespace OnlyCue.Core.Settings;

/// <summary>
/// The Windows stand-in for <c>UserDefaults</c>: a flat, string-keyed store every
/// ported settings store (LTC routing, MTC output, MIDI map, keymap, workspaces,
/// templates, …) is written against. Keys keep their macOS names (spec W4).
/// Values are held as strings so the file-backed store stays human-readable.
/// </summary>
public interface ISettingsStore
{
    string? GetString(string key);

    void SetString(string key, string value);

    void Remove(string key);

    bool Contains(string key);
}

/// <summary>Typed accessors over the string store, mirroring the
/// <c>UserDefaults</c> getters. A value of the wrong shape reads as absent.</summary>
public static class SettingsStoreExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool? GetBool(this ISettingsStore store, string key) =>
        bool.TryParse(store.GetString(key), out var value) ? value : null;

    public static void SetBool(this ISettingsStore store, string key, bool value) =>
        store.SetString(key, value ? "true" : "false");

    public static double? GetDouble(this ISettingsStore store, string key) =>
        double.TryParse(store.GetString(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    public static void SetDouble(this ISettingsStore store, string key, double value) =>
        store.SetString(key, value.ToString("R", CultureInfo.InvariantCulture));

    public static int? GetInt(this ISettingsStore store, string key) =>
        int.TryParse(store.GetString(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    public static void SetInt(this ISettingsStore store, string key, int value) =>
        store.SetString(key, value.ToString(CultureInfo.InvariantCulture));

    public static byte[]? GetData(this ISettingsStore store, string key)
    {
        var raw = store.GetString(key);
        if (raw is null)
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(raw);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static void SetData(this ISettingsStore store, string key, byte[] value) =>
        store.SetString(key, Convert.ToBase64String(value));

    public static T? GetJson<T>(this ISettingsStore store, string key) where T : class
    {
        var raw = store.GetString(key);
        if (raw is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(raw, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static void SetJson<T>(this ISettingsStore store, string key, T value) =>
        store.SetString(key, JsonSerializer.Serialize(value, JsonOptions));
}

/// <summary>Volatile store for tests and for UI-test launches.</summary>
public sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? GetString(string key) => _values.GetValueOrDefault(key);

    public void SetString(string key, string value) => _values[key] = value;

    public void Remove(string key) => _values.Remove(key);

    public bool Contains(string key) => _values.ContainsKey(key);
}
