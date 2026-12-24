using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Services.Settings;

/// <summary>
/// The file-backed <see cref="ISettingsStore"/> — Windows' <c>UserDefaults</c>
/// (spec W4). One JSON object of string values, by default at
/// <c>%APPDATA%\OnlyCue\settings.json</c>, keyed by the macOS defaults names.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Every write rewrites the whole file through a temp file in the same
/// folder and an atomic rename, so a crash mid-write leaves either the old or
/// the new file, never a torn one.</item>
/// <item>A missing, unreadable or corrupt file starts the store empty; the next
/// write replaces it. Settings are a convenience — losing them must never stop
/// the app from launching.</item>
/// <item>Thread-safe within the process: one lock guards the map and the
/// write.</item>
/// </list>
/// </remarks>
public sealed class JsonFileSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly SortedDictionary<string, string> _values;

    public JsonFileSettingsStore(string? path = null)
    {
        FilePath = path ?? DefaultPath;
        _values = Load(FilePath);
    }

    /// <summary><c>%APPDATA%\OnlyCue\settings.json</c>.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnlyCue", "settings.json");

    public string FilePath { get; }

    public string? GetString(string key)
    {
        lock (_gate)
        {
            return _values.GetValueOrDefault(key);
        }
    }

    public void SetString(string key, string value)
    {
        lock (_gate)
        {
            _values[key] = value;
            Save();
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (_values.Remove(key))
            {
                Save();
            }
        }
    }

    public bool Contains(string key)
    {
        lock (_gate)
        {
            return _values.ContainsKey(key);
        }
    }

    private void Save()
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $"{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, _values, WriteOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static SortedDictionary<string, string> Load(string path)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path))
            {
                return values;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return values;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                // A hand-edited file may hold numbers or booleans; keep their raw
                // JSON text, which the typed getters parse just the same.
                values[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()!
                    : property.Value.GetRawText();
            }

            return values;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return new SortedDictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
