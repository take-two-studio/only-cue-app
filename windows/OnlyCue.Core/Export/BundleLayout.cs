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
    public static BundleLayout Plan(
        IEnumerable<Source> sources, IEqualityComparer<string>? comparer = null, bool uniqueStems = false)
    {
        comparer ??= StringComparer.Ordinal;
        var entries = new List<(string Source, string DestName, List<Guid> ItemIds)>();
        var bundlePathByItem = new Dictionary<Guid, string>();
        var missing = new List<Guid>();
        var indexBySource = new Dictionary<string, int>(comparer);
        var usedNames = new HashSet<string>(uniqueStems ? StringComparer.OrdinalIgnoreCase : comparer);

        foreach (var source in sources)
        {
            if (source.Path is not { } path)
            {
                missing.Add(source.Id);
                continue;
            }

            if (indexBySource.TryGetValue(path, out var index))
            {
                entries[index].ItemIds.Add(source.Id);
                bundlePathByItem[source.Id] = "media/" + entries[index].DestName;
            }
            else
            {
                var destName = UniqueName(source.Name, uniqueStems, usedNames);
                indexBySource[path] = entries.Count;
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

    private static string UniqueName(string name, bool uniqueStems, HashSet<string> used)
    {
        bool Claim(string candidate) => used.Add(uniqueStems ? SwiftPath.DeletingPathExtension(candidate) : candidate);

        if (Claim(name))
        {
            return name;
        }

        var (stem, extension) = SwiftPath.Split(name);
        for (var suffix = 2; ; suffix++)
        {
            var candidate = extension.Length == 0 ? $"{stem}-{suffix}" : $"{stem}-{suffix}.{extension}";
            if (Claim(candidate))
            {
                return candidate;
            }
        }
    }
}
