using System.Globalization;
using OnlyCue.Core.Document;
using OnlyCue.Core.Planning;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// Pre-flight validation for a grandMA2 push (#683): after the cue-type filter,
/// every cue must carry a unique, non-null cue number — no renumbering; offending
/// cues are named and the push is blocked. Mirrors Swift <c>MA2PushPreflight</c>
/// (<c>OnlyCue/MA2/MA2PushPreflight.swift</c>).
/// </summary>
/// <remarks>Swift's <c>Cue</c> is a value type compared by value; here issues
/// compare their cue lists element-by-element by reference, which is the same
/// thing for cues taken from one document.</remarks>
public static class Ma2PushPreflight
{
    public abstract record Issue
    {
        private Issue()
        {
        }

        /// <summary>The filtered cue set is empty — almost always a filter mistake.</summary>
        public sealed record NoCues : Issue;

        /// <summary>Cues with no cue number, in cue-list order.</summary>
        public sealed record Unnumbered(IReadOnlyList<Cue> Cues) : Issue
        {
            public bool Equals(Unnumbered? other) => other is not null && Cues.SequenceEqual(other.Cues);

            public override int GetHashCode() => Cues.Count;
        }

        /// <summary>Cues sharing one cue number, in cue-list order.</summary>
        public sealed record DuplicateNumber(double Number, IReadOnlyList<Cue> Cues) : Issue
        {
            public bool Equals(DuplicateNumber? other) =>
                other is not null && Number.Equals(other.Number) && Cues.SequenceEqual(other.Cues);

            public override int GetHashCode() => HashCode.Combine(Number, Cues.Count);
        }
    }

    public static IReadOnlyList<Issue> Validate(IReadOnlyList<Cue> cues)
    {
        if (cues.Count == 0)
        {
            return [new Issue.NoCues()];
        }

        var issues = new List<Issue>();

        var unnumbered = cues.Where(cue => cue.CueNumber is null).ToList();
        if (unnumbered.Count > 0)
        {
            issues.Add(new Issue.Unnumbered(unnumbered));
        }

        // Group by integer thousandths — the rounding MA2CueNumber applies in the
        // XML — keeping first-appearance order so the report is stable.
        var cuesByNumber = new Dictionary<long, List<Cue>>();
        var numberOrder = new List<long>();
        foreach (var cue in cues)
        {
            if (cue.CueNumber is not { } number)
            {
                continue;
            }

            var thousandths = (long)Math.Round(number * 1000, MidpointRounding.AwayFromZero);
            if (!cuesByNumber.TryGetValue(thousandths, out var group))
            {
                group = [];
                cuesByNumber[thousandths] = group;
                numberOrder.Add(thousandths);
            }

            group.Add(cue);
        }

        foreach (var thousandths in numberOrder)
        {
            var group = cuesByNumber[thousandths];
            if (group.Count > 1)
            {
                issues.Add(new Issue.DuplicateNumber(thousandths / 1000.0, group));
            }
        }

        return issues;
    }

    /// <summary>One-line copy for an issue. Mirrors Swift <c>MA2PushSheet.describe(_:)</c>.</summary>
    public static string Describe(Issue issue) => issue switch
    {
        Issue.NoCues => "No cues match the current filter.",
        Issue.Unnumbered unnumbered =>
            string.Create(CultureInfo.InvariantCulture, $"{unnumbered.Cues.Count} cue(s) have no cue number."),
        Issue.DuplicateNumber duplicate => string.Create(
            CultureInfo.InvariantCulture,
            $"Cue number {FadeTimeFormatting.FormatNumber(duplicate.Number)} is used by {duplicate.Cues.Count} cues."),
        _ => throw new ArgumentOutOfRangeException(nameof(issue))
    };
}

/// <summary>
/// Pre-flight for a multi-song push (#765): each song is validated on its
/// post-auto-fill cues (#763), and the batch is checked for cross-song
/// collisions — sequence slots always, executors only when assigned (#764).
/// All-or-nothing. Mirrors Swift <c>MA2BatchPreflight</c>
/// (<c>OnlyCue/MA2/MA2BatchPreflight.swift</c>).
/// </summary>
public static class Ma2BatchPreflight
{
    /// <summary>One selected song: its full cue list, the global type filter, and
    /// its push target. Auto-fill runs on the full list, then the filter — the
    /// order the push uses.</summary>
    public sealed record Song(Guid ItemId, IReadOnlyList<Cue> Cues, IReadOnlyCollection<Guid> IncludedTypeIds, Ma2PushTarget Target);

    /// <summary>Cue-level issues for one song (only songs with issues appear).</summary>
    public sealed record SongIssues(Guid ItemId, IReadOnlyList<Ma2PushPreflight.Issue> Issues)
    {
        public bool Equals(SongIssues? other) =>
            other is not null && ItemId == other.ItemId && Issues.SequenceEqual(other.Issues);

        public override int GetHashCode() => ItemId.GetHashCode();
    }

    /// <summary>A collision between songs.</summary>
    public abstract record CrossIssue
    {
        private CrossIssue()
        {
        }

        public sealed record DuplicateSequenceSlot(int Slot, IReadOnlyList<Guid> ItemIds) : CrossIssue
        {
            public bool Equals(DuplicateSequenceSlot? other) =>
                other is not null && Slot == other.Slot && ItemIds.SequenceEqual(other.ItemIds);

            public override int GetHashCode() => Slot;
        }

        public sealed record DuplicateExecutor(int Page, int Number, IReadOnlyList<Guid> ItemIds) : CrossIssue
        {
            public bool Equals(DuplicateExecutor? other) =>
                other is not null && Page == other.Page && Number == other.Number && ItemIds.SequenceEqual(other.ItemIds);

            public override int GetHashCode() => HashCode.Combine(Page, Number);
        }
    }

    public sealed record Result(IReadOnlyList<SongIssues> PerSong, IReadOnlyList<CrossIssue> Cross)
    {
        public bool IsClear => PerSong.Count == 0 && Cross.Count == 0;
    }

    public static Result Validate(IReadOnlyList<Song> songs)
    {
        var perSong = new List<SongIssues>();
        foreach (var song in songs)
        {
            var filtered = Ma2CueTypeFilter.Cues(AutoFilled(song.Cues), song.IncludedTypeIds);
            var issues = Ma2PushPreflight.Validate(filtered);
            if (issues.Count > 0)
            {
                perSong.Add(new SongIssues(song.ItemId, issues));
            }
        }

        var cross = new List<CrossIssue>();
        foreach (var (slot, ids) in Duplicates(songs.Select(song => (song.Target.SequenceSlot, song.ItemId))))
        {
            cross.Add(new CrossIssue.DuplicateSequenceSlot(slot, ids));
        }

        var executors = songs
            .Where(song => song.Target.Executor is not null)
            .Select(song => (song.Target.Executor!.Value, song.ItemId));
        foreach (var (executor, ids) in Duplicates(executors))
        {
            cross.Add(new CrossIssue.DuplicateExecutor(executor.Page, executor.Number, ids));
        }

        return new Result(perSong, cross);
    }

    /// <summary>Applies the auto-fill numbers to copies, previewing what the push
    /// will send without mutating the document.</summary>
    private static List<Cue> AutoFilled(IReadOnlyList<Cue> cues)
    {
        var assignments = CueNumberAutoFill.Assignments(cues);
        if (assignments.Count == 0)
        {
            return cues.ToList();
        }

        return cues.Select(cue =>
        {
            if (!assignments.TryGetValue(cue.Id, out var number))
            {
                return cue;
            }

            var copy = cue.DeepClone();
            copy.CueNumber = number;
            return copy;
        }).ToList();
    }

    /// <summary>Keys used by more than one id, in first-appearance order.</summary>
    private static List<(TKey Key, IReadOnlyList<Guid> Ids)> Duplicates<TKey>(IEnumerable<(TKey Key, Guid Id)> entries)
        where TKey : notnull
    {
        var idsByKey = new Dictionary<TKey, List<Guid>>();
        var order = new List<TKey>();
        foreach (var (key, id) in entries)
        {
            if (!idsByKey.TryGetValue(key, out var ids))
            {
                ids = [];
                idsByKey[key] = ids;
                order.Add(key);
            }

            ids.Add(id);
        }

        return order
            .Where(key => idsByKey[key].Count > 1)
            .Select(key => (key, (IReadOnlyList<Guid>)idsByKey[key]))
            .ToList();
    }
}

/// <summary>
/// The cue-type filter every export and push applies: empty = all types.
/// Mirrors Swift <c>CueExportFilter</c> (<c>OnlyCue/Document/CueExportFilter.swift</c>).
/// </summary>
/// <remarks>Kept internal to the MA2 package: the exporters own the public port
/// of this contract.</remarks>
internal static class Ma2CueTypeFilter
{
    public static IReadOnlyList<Cue> Cues(IReadOnlyList<Cue> cues, IReadOnlyCollection<Guid> onlyTypeIds) =>
        onlyTypeIds.Count == 0 ? cues : cues.Where(cue => onlyTypeIds.Contains(cue.TypeId)).ToList();
}
