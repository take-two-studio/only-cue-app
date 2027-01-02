using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// Pure planner for Export Bundle (#640): decides the <c>media/</c> folder layout
/// for media items whose source files have already been located. Dedupes files
/// shared by several items, renames name collisions deterministically (<c>-2</c>,
/// <c>-3</c>, … before the extension), assigns each item its <c>bundlePath</c>
/// (<c>media/&lt;name&gt;</c>), and lists the items whose file couldn't be
/// located. Also reused flat by the PotPlayer export. Mirrors Swift
/// <c>BundleLayout</c> (<c>OnlyCue/Utilities/BundleLayout.swift</c>).
/// </summary>
public sealed class BundleLayout
{
    /// <summary>One media item and where its file was found (<c>null</c> = not
    /// located). Swift's <c>url</c> becomes a file-system path.</summary>
    public sealed record Source(Guid Id, string Name, string? Path);

    /// <summary>One unique source file, copied to <c>media/&lt;DestName&gt;</c>
    /// and shared by <see cref="ItemIds"/>.</summary>
    public sealed record Entry(string Source, string DestName, IReadOnlyList<Guid> ItemIds);

    private BundleLayout(IReadOnlyList<Entry> entries, IReadOnlyDictionary<Guid, string> bundlePathByItem, IReadOnlyList<Guid> missing)
    {
        Entries = entries;
        BundlePathByItem = bundlePathByItem;
        Missing = missing;
    }

    /// <summary>One entry per unique source file, in first-seen order.</summary>
    public IReadOnlyList<Entry> Entries { get; }

    /// <summary>Each located item's <c>bundlePath</c>, e.g. <c>"media/Intro.wav"</c>.</summary>
    public IReadOnlyDictionary<Guid, string> BundlePathByItem { get; }

    /// <summary>Items whose source couldn't be located — the "some files can't
    /// be included" list.</summary>
    public IReadOnlyList<Guid> Missing { get; }

    /// <summary>
    /// Plans the layout. <paramref name="comparer"/> decides when two source
    /// paths are the same file and when two destination names collide; the
    /// default is exact (ordinal) matching, as Swift's <c>URL</c> / <c>Set</c>
    /// equality is. Pass <see cref="StringComparer.OrdinalIgnoreCase"/> on a
    /// case-insensitive file system, where <c>Track.wav</c> and
    /// <c>track.wav</c> cannot both exist in <c>media/</c>.
    /// <paramref name="uniqueStems"/> also keeps names apart without their
    /// extension, ignoring case, for an export that writes a
    /// <c>&lt;stem&gt;.pbf</c> beside each file.
    /// </summary>
    /// <param name="keepingNamesIn">Where the files will end up. A source already there keeps its
    /// name, so a project playing from the folder being replaced does not find another clip's audio
    /// at the old path (#907).</param>
    /// <param name="resolve">Gives the real file, which several paths can lead to through links.</param>
    public static BundleLayout Plan(
        IEnumerable<Source> sources,
        IEqualityComparer<string>? comparer = null,
        bool uniqueStems = false,
        string? keepingNamesIn = null,
        Func<string, string>? resolve = null)
    {
        comparer ??= StringComparer.Ordinal;
        resolve ??= path => path;
        var all = sources.Select(source => (source.Id, source.Name, source.Path, File: source.Path is null ? null : resolve(source.Path))).ToList();
        var entries = new List<(string Source, string DestName, List<Guid> ItemIds)>();
        var bundlePathByItem = new Dictionary<Guid, string>();
        var missing = new List<Guid>();
        var indexBySource = new Dictionary<string, int>(comparer);
        var usedNames = new HashSet<string>(uniqueStems ? StringComparer.OrdinalIgnoreCase : comparer);
        var keptNames = new Dictionary<string, string>(comparer);
        if (keepingNamesIn is not null)
        {
            var folder = resolve(keepingNamesIn);
            foreach (var file in all.Select(source => source.File).OfType<string>())
            {
                var name = Path.GetFileName(file);
                if (comparer.Equals(Path.GetDirectoryName(file), folder) && !keptNames.ContainsKey(file) && Claim(name, uniqueStems, usedNames))
                {
                    keptNames[file] = name;
                }
            }
        }

        foreach (var source in all)
        {
            if (source.Path is not { } path || source.File is not { } file)
            {
                missing.Add(source.Id);
                continue;
            }

            if (indexBySource.TryGetValue(file, out var index))
            {
                entries[index].ItemIds.Add(source.Id);
                bundlePathByItem[source.Id] = "media/" + entries[index].DestName;
            }
            else
            {
                var destName = keptNames.GetValueOrDefault(file) ?? UniqueName(source.Name, uniqueStems, usedNames);
                indexBySource[file] = entries.Count;
                entries.Add((path, destName, [source.Id]));
                bundlePathByItem[source.Id] = "media/" + destName;
            }
        }

        return new BundleLayout(
            [.. entries.Select(entry => new Entry(entry.Source, entry.DestName, entry.ItemIds.AsReadOnly()))],
            bundlePathByItem,
            missing);
    }

    /// <summary>
    /// The sources the export actions plan from: every item's
    /// <c>Media.DisplayName</c> and the path <paramref name="locate"/> finds for
    /// it (Swift: <c>MediaReveal.revealURL(for:)</c>), in item order.
    /// </summary>
    public static IReadOnlyList<Source> Sources(ProjectModel model, Func<MediaItem, string?> locate) =>
        [.. model.Items.Select(item => new Source(item.Id, item.Media.DisplayName, locate(item)))];

    /// <summary>
    /// A deep copy of <paramref name="model"/> with every item's
    /// <c>Media.BundlePath</c> set from this layout — <c>null</c> for an item
    /// not in it, clearing any stale value. The pure half of Swift
    /// <c>BundleWriter.write</c>.
    /// </summary>
    public ProjectModel Stamp(ProjectModel model)
    {
        var stamped = model.DeepClone();
        foreach (var item in stamped.Items)
        {
            item.Media.BundlePath = BundlePathByItem.TryGetValue(item.Id, out var path) ? path : null;
        }

        return stamped;
    }

    /// <summary>Takes <paramref name="name"/> if it is still free.</summary>
    private static bool Claim(string name, bool uniqueStems, HashSet<string> used) =>
        used.Add(uniqueStems ? SwiftPath.DeletingPathExtension(name) : name);

    private static string UniqueName(string name, bool uniqueStems, HashSet<string> used)
    {
        if (Claim(name, uniqueStems, used))
        {
            return name;
        }

        var (stem, extension) = SwiftPath.Split(name);
        for (var suffix = 2; ; suffix++)
        {
            var candidate = extension.Length == 0 ? $"{stem}-{suffix}" : $"{stem}-{suffix}.{extension}";
            if (Claim(candidate, uniqueStems, used))
            {
                return candidate;
            }
        }
    }
}
