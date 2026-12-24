using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Document;

/// <summary>
/// Cue-type templates. Mirrors Swift <c>TemplateStore</c>
/// (<c>OnlyCue/Document/TemplateStore.swift</c>): the static members are the
/// Swift API — the <c>.cuelist-template</c> codec and file helpers, the
/// append-merge rule and the New-from-Template hand-off slot. An instance is
/// the Windows template library, persisted in an <see cref="ISettingsStore"/>
/// (spec W4) rather than a folder of files.
/// </summary>
/// <remarks>
/// Append-merge is pure: assigning fresh ids to loaded types and appending them
/// is the caller's job (through <c>CueCommands.AddCuePointType</c>), so the
/// merge is testable without I/O. ADR-015.
/// </remarks>
public sealed class TemplateStore
{
    /// <summary>The template file extension, shared with macOS.</summary>
    public const string FileExtension = "cuelist-template";

    /// <summary>Settings key holding the library as a JSON array.</summary>
    public const string StorageKey = "cueListTemplates";

    private readonly ISettingsStore _settings;

    public TemplateStore(ISettingsStore settings)
    {
        _settings = settings;
    }

    /// <summary>
    /// Hand-off slot for File → New from Template…: the command loads the chosen
    /// template here, then creates a new document, which reads and clears it
    /// (<see cref="NewDocument"/>). <c>null</c> the rest of the time, so a plain
    /// New is unaffected and a stale stash cannot leak. UI-thread only.
    /// </summary>
    public static CueListTemplate? PendingNewDocumentTemplate { get; set; }

    /// <summary>Reads and clears <see cref="PendingNewDocumentTemplate"/>.</summary>
    public static CueListTemplate? ConsumePendingNewDocumentTemplate()
    {
        var pending = PendingNewDocumentTemplate;
        PendingNewDocumentTemplate = null;
        return pending;
    }

    /// <summary>
    /// A fresh document, starting with the pending template's types (fresh ids)
    /// when New from Template… is mid-flight, else the canonical five. Mirrors
    /// the pickup in Swift's <c>CueListDocument.init()</c>.
    /// </summary>
    public static CueListDocument NewDocument() =>
        CueListDocument.CreateNew(ConsumePendingNewDocumentTemplate()?.CuePointTypes);

    /// <summary><c>%USERPROFILE%\Documents\OnlyCue\Templates</c> — the Windows
    /// counterpart of <c>~/Documents/OnlyCue/Templates</c>, for import/export.</summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OnlyCue", "Templates");

    /// <summary>Pretty-printed, sorted-keys JSON, as Swift writes it.</summary>
    public static byte[] Encode(CueListTemplate template) => SortedJson.Serialize(template, CuelistJson.Options);

    /// <summary>Throws <see cref="JsonException"/> on anything that is not a template.</summary>
    public static CueListTemplate Decode(byte[] data) =>
        JsonSerializer.Deserialize<CueListTemplate>(data, CuelistJson.Options)
        ?? throw new JsonException("not a cue list template");

    /// <summary>Writes a <c>.cuelist-template</c> file, creating its folder on first use.</summary>
    public static void SaveFile(CueListTemplate template, string path)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } directory)
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, Encode(template));
    }

    public static CueListTemplate LoadFile(string path) => Decode(File.ReadAllBytes(path));

    /// <summary>Every <c>*.cuelist-template</c> in <paramref name="directory"/>,
    /// sorted by file name; empty (not an error) when the folder does not exist.</summary>
    public static IReadOnlyList<string> ListFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory)
            .Where(path => string.Equals(Path.GetExtension(path), "." + FileExtension, StringComparison.Ordinal))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Append-merge the template's types after <paramref name="types"/>. Each
    /// loaded type is a copy with a fresh id, so loading the same template twice
    /// never duplicates ids and existing cues' type ids are unaffected. ADR-015.
    /// </summary>
    public static List<CuePointType> AppendMerge(CueListTemplate template, IReadOnlyList<CuePointType> types)
    {
        var merged = types.ToList();
        foreach (var type in template.CuePointTypes)
        {
            var fresh = type.DeepClone();
            fresh.Id = Guid.NewGuid();
            merged.Add(fresh);
        }

        return merged;
    }

    // MARK: - Library (instance)

    /// <summary>Every saved template, sorted by name. A corrupt stored value
    /// reads as an empty library rather than failing.</summary>
    public IReadOnlyList<CueListTemplate> List() =>
        ReadAll().OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Saves <paramref name="template"/>, replacing one with the same name.</summary>
    public void Save(CueListTemplate template)
    {
        var all = ReadAll();
        all.RemoveAll(existing => SameName(existing.Name, template.Name));
        all.Add(CloneOf(template));
        WriteAll(all);
    }

    /// <summary>The template named <paramref name="name"/>, or <c>null</c>.</summary>
    public CueListTemplate? Load(string name) => ReadAll().FirstOrDefault(template => SameName(template.Name, name));

    /// <summary>Removes the named template; <c>false</c> when there was none.</summary>
    public bool Delete(string name)
    {
        var all = ReadAll();
        if (all.RemoveAll(template => SameName(template.Name, name)) == 0)
        {
            return false;
        }

        WriteAll(all);
        return true;
    }

    private static bool SameName(string lhs, string rhs) =>
        string.Equals(lhs.Trim(), rhs.Trim(), StringComparison.OrdinalIgnoreCase);

    private static CueListTemplate CloneOf(CueListTemplate template) => new()
    {
        SchemaVersion = template.SchemaVersion,
        Name = template.Name,
        CuePointTypes = template.CuePointTypes.Select(type => type.DeepClone()).ToList()
    };

    private List<CueListTemplate> ReadAll()
    {
        if (_settings.GetString(StorageKey) is not { } raw)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CueListTemplate>>(raw, CuelistJson.Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void WriteAll(List<CueListTemplate> templates) =>
        _settings.SetString(StorageKey, JsonSerializer.Serialize(templates, CuelistJson.Options));
}
