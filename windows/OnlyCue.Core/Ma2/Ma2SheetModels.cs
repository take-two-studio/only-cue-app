using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// The decision logic of the "Send to grandMA2…" batch sheet (#765): pick songs,
/// give each a unique sequence slot and an optional executor, apply one global
/// cue-type filter, pre-flight, push. Mirrors Swift <c>MA2BatchPushModel</c> and
/// the non-layout helpers of <c>MA2BatchPushSheet</c>
/// (<c>OnlyCue/UI/MA2BatchPushModel.swift</c> and <c>MA2BatchPushSheet.swift</c>).
/// </summary>
public sealed class Ma2BatchPushModel
{
    /// <summary>One project song as the presenter hands it in.</summary>
    public sealed record SongInput(Guid ItemId, string Name, IReadOnlyList<Cue> Cues, Ma2PushTarget? Saved);

    /// <summary>One editable song row. Mutable: the sheet binds to its fields.</summary>
    public sealed class Row
    {
        internal Row(SongInput song, bool isSelected, string slotText, string executorText)
        {
            ItemId = song.ItemId;
            Name = song.Name;
            Cues = song.Cues;
            Saved = song.Saved;
            IsSelected = isSelected;
            SlotText = slotText;
            ExecutorText = executorText;
            TypedMaName = Ma2Name.Saved(song.Saved?.SequenceName, Name, Slot);
        }

        public Guid ItemId { get; }

        public string Name { get; }

        public IReadOnlyList<Cue> Cues { get; }

        public Ma2PushTarget? Saved { get; }

        public bool IsSelected { get; set; }

        public string SlotText { get; set; }

        public string ExecutorText { get; set; }

        /// <summary>0 when the field holds no number, which blocks the push.</summary>
        internal int Slot => int.TryParse(SlotText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var slot) ? slot : 0;

        /// <summary>The usable part of a typed name; <c>null</c> for the default.</summary>
        internal string? TypedMaName { get; private set; }

        /// <summary>The sequence name that will be sent (#908): reads back what is left of
        /// the typed text.</summary>
        public string MaName
        {
            get => TypedMaName ?? Ma2Name.Sanitize(Name, Slot);
            set => TypedMaName = Ma2Name.Typed(value, Name, Slot);
        }

        public int CueCount => Cues.Count;

        public int UnnumberedCount => Cues.Count(cue => cue.CueNumber is null);

        /// <summary><c>"3 cues · 2 will be auto-numbered"</c>.</summary>
        public string StatusText
        {
            get
            {
                var text = string.Create(CultureInfo.InvariantCulture, $"{CueCount} cue{(CueCount == 1 ? "" : "s")}");
                return UnnumberedCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{text} · {UnnumberedCount} will be auto-numbered")
                    : text;
            }
        }
    }

    public Ma2BatchPushModel(IReadOnlyList<SongInput> songs, Guid? activeItemId, Guid? preselect)
    {
        var usedSlots = songs.Where(song => song.Saved is not null).Select(song => song.Saved!.SequenceSlot).ToHashSet();
        var nextSlot = 1;
        int AllocateSlot()
        {
            while (usedSlots.Contains(nextSlot))
            {
                nextSlot++;
            }

            usedSlots.Add(nextSlot);
            return nextSlot;
        }

        var checkedId = preselect ?? activeItemId;
        ScrollTarget = checkedId;
        Rows = songs.Select(song =>
        {
            var slot = song.Saved?.SequenceSlot ?? AllocateSlot();
            return new Row(
                song,
                song.ItemId == checkedId,
                slot.ToString(CultureInfo.InvariantCulture),
                Ma2ExecutorField.Text(song.Saved?.ExecutorPage, song.Saved?.ExecutorNumber));
        }).ToList();
    }

    /// <summary>One row per project song, pre-checking <paramref name="preselect"/>
    /// (or the active song). Mirrors Swift <c>MA2PushSheetPresenter.makeModel</c>;
    /// the presenter ignores a re-trigger while a model is already showing.</summary>
    public static Ma2BatchPushModel ForProject(ProjectModel project, Guid? preselect) => new(
        project.Items.Select(item => new SongInput(item.Id, item.ResolvedName, item.Cues, item.Ma2PushTarget)).ToList(),
        project.ActiveItemId,
        preselect);

    public IReadOnlyList<Row> Rows { get; }

    /// <summary>Global cue-type filter; empty = every cue.</summary>
    public HashSet<Guid> IncludedTypeIds { get; } = [];

    /// <summary>The pre-checked song the sheet scrolls into view on open.</summary>
    public Guid? ScrollTarget { get; }

    public IReadOnlyList<Row> SelectedRows => Rows.Where(row => row.IsSelected).ToList();

    public Ma2PushTarget Target(Row row)
    {
        var executor = Ma2ExecutorField.Parse(row.ExecutorText);
        return new Ma2PushTarget
        {
            SequenceSlot = row.Slot,
            TimecodeSlot = row.Saved?.TimecodeSlot ?? 1,
            ExecutorPage = executor?.Page,
            ExecutorNumber = executor?.Number,
            TimecodeCommand = row.Saved?.TimecodeCommand ?? Ma2TimecodeCommand.Goto,
            IncludedTypeIds = IncludedTypeIds.ToList(),
            SequenceName = row.TypedMaName
        };
    }

    public Ma2BatchPreflight.Result Preflight => Ma2BatchPreflight.Validate(SelectedRows
        .Select(row => new Ma2BatchPreflight.Song(row.ItemId, row.Cues, IncludedTypeIds.ToList(), Target(row)))
        .ToList());

    /// <summary>Every selected song has a valid target and the batch pre-flight is
    /// clear (all-or-nothing).</summary>
    public bool CanPush
    {
        get
        {
            var selected = SelectedRows;
            return selected.Count > 0 && selected.All(row => Target(row).IsValid) && Preflight.IsClear;
        }
    }

    /// <summary>The pre-flight banner lines: cross-song collisions first, then
    /// each song's own issues prefixed with its name.</summary>
    public IReadOnlyList<string> PreflightMessages()
    {
        var result = Preflight;
        var messages = result.Cross.Select(issue => issue switch
        {
            Ma2BatchPreflight.CrossIssue.DuplicateSequenceSlot slot => string.Create(
                CultureInfo.InvariantCulture,
                $"Sequence slot {slot.Slot} is used by {slot.ItemIds.Count} songs — give each a unique slot."),
            Ma2BatchPreflight.CrossIssue.DuplicateExecutor executor => string.Create(
                CultureInfo.InvariantCulture,
                $"Executor {executor.Page}.{executor.Number} is used by {executor.ItemIds.Count} songs — give each a unique executor."),
            _ => throw new InvalidOperationException()
        }).ToList();
        foreach (var song in result.PerSong)
        {
            var name = Rows.FirstOrDefault(row => row.ItemId == song.ItemId)?.Name ?? "A song";
            messages.AddRange(song.Issues.Select(issue => $"{name}: {Ma2PushPreflight.Describe(issue)}"));
        }

        return messages;
    }

    /// <summary>Something about the names to tell the user. It never blocks the push.</summary>
    public abstract record NameIssue
    {
        public sealed record SharedName(string MaName, int SongCount) : NameIssue;

        public sealed record NoUsableName(string Song, string MaName) : NameIssue;

        /// <summary>Cues with a name of which nothing can be sent.</summary>
        public sealed record UnnamedCues(string Song, int CueCount) : NameIssue;

        /// <summary>Cues with notes of which nothing can be sent.</summary>
        public sealed record UnsentNotes(string Song, int CueCount) : NameIssue;
    }

    public IReadOnlyList<NameIssue> NameIssues()
    {
        var selected = SelectedRows;
        var issues = new List<NameIssue>();
        issues.AddRange(selected.GroupBy(row => row.MaName).Where(group => group.Count() > 1)
            .Select(group => new NameIssue.SharedName(group.Key, group.Count())));
        issues.AddRange(selected
            .Where(row => row.TypedMaName is null && Ma2Name.FromSong(row.Name) is null)
            .Select(row => new NameIssue.NoUsableName(row.Name, row.MaName)));
        foreach (var row in selected)
        {
            var cues = Ma2CueTypeFilter.Cues(row.Cues, IncludedTypeIds.ToList());
            var unnamed = cues.Count(cue => !string.IsNullOrWhiteSpace(cue.Name) && Ma2Name.CueText(cue.Name).Length == 0);
            var unsent = cues.Count(cue => !string.IsNullOrWhiteSpace(cue.Notes) && Ma2Name.Note(cue.Notes).Length == 0);
            if (unnamed > 0)
            {
                issues.Add(new NameIssue.UnnamedCues(row.Name, unnamed));
            }

            if (unsent > 0)
            {
                issues.Add(new NameIssue.UnsentNotes(row.Name, unsent));
            }
        }

        return issues;
    }

    public string HeaderText(string host) => string.Create(
        CultureInfo.InvariantCulture,
        $"{SelectedRows.Count} of {Rows.Count} songs selected  ·  {(host.Length == 0 ? "no console configured" : host)}");

    public string PushButtonTitle
    {
        get
        {
            var count = SelectedRows.Count;
            return string.Create(CultureInfo.InvariantCulture, $"Push {count} song{(count == 1 ? "" : "s")}…");
        }
    }

    public IReadOnlyList<Ma2BatchPushPlan.Selection> Selections() =>
        SelectedRows.Select(row => new Ma2BatchPushPlan.Selection(row.ItemId, Target(row))).ToList();

    /// <summary>Each selected song's target, captured before the push starts.</summary>
    public IReadOnlyDictionary<Guid, Ma2PushTarget> SelectedTargets() =>
        SelectedRows.ToDictionary(row => row.ItemId, Target);

    /// <summary>Only songs that reached the console have their target persisted —
    /// a re-push should remember a confirmed configuration (#765).</summary>
    public static IReadOnlyDictionary<Guid, Ma2PushTarget> TargetsToPersist(
        IReadOnlyList<Ma2SongProgress> songs,
        IReadOnlyDictionary<Guid, Ma2PushTarget> targets) => songs
        .Where(song => song.State.Status == Ma2StepStatus.Done && targets.ContainsKey(song.ItemId))
        .ToDictionary(song => song.ItemId, song => targets[song.ItemId]);

    /// <summary>The undo action name for persisting the pushed targets.</summary>
    public const string PersistTargetsActionName = "Set grandMA2 Targets";

    public static string ProgressNote(Ma2StepState state) => state.Status switch
    {
        Ma2StepStatus.Pending => "queued",
        Ma2StepStatus.Running => "pushing…",
        Ma2StepStatus.Done => "done",
        _ => state.Message ?? string.Empty
    };

    public static string SummaryText(int succeeded, int failed) =>
        string.Create(CultureInfo.InvariantCulture, $"{succeeded} done · {failed} failed");
}

/// <summary>
/// The target form shared by Swift <c>MA2PushSheet</c> and
/// <c>MA2PluginExportSheet</c>: pre-filled from the clip's saved target (or slot
/// 1 / executor 1.1 / Goto), with the sequence name defaulting to the clip's
/// sanitised name. Also the item routing of <c>MA2PushSheetPresenter</c> /
/// <c>MA2PluginExportPresenter</c>.
/// </summary>
public sealed class Ma2TargetForm
{
    public string SequenceName { get; set; } = string.Empty;

    public int SequenceSlot { get; set; }

    public int TimecodeSlot { get; set; }

    public int ExecutorPage { get; set; }

    public int ExecutorNumber { get; set; }

    public Ma2TimecodeCommand TimecodeCommand { get; set; }

    public HashSet<Guid> IncludedTypeIds { get; } = [];

    public static Ma2TargetForm From(MediaItem item)
    {
        var saved = item.Ma2PushTarget;
        var sequenceSlot = saved?.SequenceSlot ?? 1;
        var form = new Ma2TargetForm
        {
            SequenceSlot = sequenceSlot,
            TimecodeSlot = saved?.TimecodeSlot ?? 1,
            ExecutorPage = saved?.ExecutorPage ?? 1,
            ExecutorNumber = saved?.ExecutorNumber ?? 1,
            TimecodeCommand = saved?.TimecodeCommand ?? Ma2TimecodeCommand.Goto,
            SequenceName = Ma2Name.Saved(saved?.SequenceName, item.ResolvedName, sequenceSlot)
                ?? Ma2Name.Sanitize(item.ResolvedName, sequenceSlot)
        };
        form.IncludedTypeIds.UnionWith(saved?.IncludedTypeIds ?? []);
        return form;
    }

    /// <summary>An empty name means "derive at push time".</summary>
    public Ma2PushTarget CurrentTarget() => new()
    {
        SequenceSlot = SequenceSlot,
        TimecodeSlot = TimecodeSlot,
        ExecutorPage = ExecutorPage,
        ExecutorNumber = ExecutorNumber,
        TimecodeCommand = TimecodeCommand,
        IncludedTypeIds = IncludedTypeIds.ToList(),
        SequenceName = SequenceName.Length == 0 ? null : SequenceName
    };

    /// <summary>1-based slots/pages/executors and a real TCP port.</summary>
    public bool IsConfigurationValid(int port) => CurrentTarget().IsValid && Ma2ConnectionSettings.IsValidPort(port);

    /// <summary>The requested item, else the active one; <c>null</c> if neither exists.</summary>
    public static MediaItem? ResolveItem(ProjectModel model, Guid? requestedItemId)
    {
        var itemId = requestedItemId ?? model.ActiveItemId;
        return model.Items.FirstOrDefault(item => item.Id == itemId);
    }
}
