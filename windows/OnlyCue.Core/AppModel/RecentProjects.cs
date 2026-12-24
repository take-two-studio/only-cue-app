using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.AppModel;

/// <summary>One row on the start page's recent-projects list (#591). Mirrors
/// Swift <c>RecentProject</c> (<c>OnlyCue/Utilities/RecentProjectsModel.swift</c>),
/// keyed by file path instead of URL.</summary>
/// <param name="Folder">The parent folder, in full — Windows has no
/// <c>~</c> convention to abbreviate it to.</param>
/// <param name="Date">Last-write time (UTC) when the file exists.</param>
public sealed record RecentProject(string Path, string Name, string Folder, DateTime? Date, bool Exists);

/// <summary>
/// Maps recent-document paths to displayable rows and computes list edits.
/// Mirrors Swift <c>RecentProjectsModel</c>.
/// </summary>
public static class RecentProjectsModel
{
    /// <summary>Maps a newest-first path list to rows, preserving order. A path
    /// whose file is gone is still returned, so the UI can grey it out and offer
    /// removal.</summary>
    public static IReadOnlyList<RecentProject> Recents(IEnumerable<string> paths) =>
        paths.Select(path =>
        {
            var exists = File.Exists(path);
            return new RecentProject(
                path,
                System.IO.Path.GetFileNameWithoutExtension(path),
                System.IO.Path.GetDirectoryName(path) ?? string.Empty,
                exists ? File.GetLastWriteTimeUtc(path) : null,
                exists);
        }).ToList();

    /// <summary>The list with <paramref name="path"/> removed. Paths compare
    /// case-insensitively, as the Windows file system does.</summary>
    public static IReadOnlyList<string> Removing(string path, IEnumerable<string> paths) =>
        paths.Where(candidate => !SamePath(candidate, path)).ToList();

    internal static bool SamePath(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The recent-documents list itself. macOS gets it from
/// <c>NSDocumentController</c>; Windows keeps it in the settings store (spec
/// W4) as a JSON array of paths, newest first. There is no macOS key to mirror,
/// so <see cref="StorageKey"/> is a Windows name.
/// </summary>
public sealed class RecentProjectsStore
{
    public const string StorageKey = "recentProjects.v1";

    /// <summary><c>NSDocumentController</c>'s default
    /// <c>maximumRecentDocumentCount</c>.</summary>
    public const int MaximumCount = 10;

    private readonly ISettingsStore _settings;
    private List<string> _paths;

    public RecentProjectsStore(ISettingsStore settings)
    {
        _settings = settings;
        _paths = Read(settings);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<string> Paths => _paths;

    /// <summary>Moves (or adds) <paramref name="path"/> to the front.</summary>
    public void NoteOpened(string path)
    {
        var next = RecentProjectsModel.Removing(path, _paths).ToList();
        next.Insert(0, path);
        if (next.Count > MaximumCount)
        {
            next.RemoveRange(MaximumCount, next.Count - MaximumCount);
        }

        Write(next);
    }

    public void Remove(string path) => Write(RecentProjectsModel.Removing(path, _paths).ToList());

    public void Clear() => Write([]);

    /// <summary>The rows for the start page.</summary>
    public IReadOnlyList<RecentProject> Load() => RecentProjectsModel.Recents(_paths);

    private void Write(List<string> next)
    {
        _paths = next;
        _settings.SetString(StorageKey, JsonSerializer.Serialize(_paths));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static List<string> Read(ISettingsStore settings)
    {
        var raw = settings.GetString(StorageKey);
        if (raw is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(raw)?.Where(path => !string.IsNullOrEmpty(path)).ToList()
                   ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Session-scoped tracker for one-shot first-launch hints: survives view
/// rebuilds within one launch, so a hint fires at most once. Mirrors Swift
/// <c>FirstLaunchHintTracker</c> (<c>OnlyCue/Utilities/FirstLaunchHintTracker.swift</c>).
/// </summary>
public sealed class FirstLaunchHintTracker
{
    public static FirstLaunchHintTracker Shared { get; } = new();

    public bool HasShownWaveformZoomHint { get; private set; }

    public void MarkShown() => HasShownWaveformZoomHint = true;

    public void ResetForTesting() => HasShownWaveformZoomHint = false;
}
