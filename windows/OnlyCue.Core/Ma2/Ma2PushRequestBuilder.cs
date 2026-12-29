using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Planning;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// A push request either blocked by pre-flight issues or ready with its payload.
/// Stands in for Swift's three <c>Outcome</c> / <c>CommandOutcome</c> /
/// <c>PluginOutcome</c> enums, which differ only in the ready payload.
/// </summary>
public sealed record Ma2PushOutcome<T>
    where T : class
{
    private Ma2PushOutcome(IReadOnlyList<Ma2PushPreflight.Issue> issues, T? ready)
    {
        Issues = issues;
        Ready = ready;
    }

    /// <summary>Empty when ready.</summary>
    public IReadOnlyList<Ma2PushPreflight.Issue> Issues { get; }

    /// <summary><c>null</c> when blocked.</summary>
    public T? Ready { get; }

    public bool IsBlocked => Ready is null;

    public static Ma2PushOutcome<T> Blocked(IReadOnlyList<Ma2PushPreflight.Issue> issues) => new(issues, null);

    public static Ma2PushOutcome<T> ReadyWith(T ready) => new([], ready);
}

/// <summary>
/// Glue between a media item and a push (#683): applies the saved cue-type
/// filter, runs the pre-flight, and assembles the plan / command list / plugin
/// from the clip's resolved name, start timecode and duration. Mirrors Swift
/// <c>MA2PushRequestBuilder</c> (<c>OnlyCue/MA2/MA2PushRequestBuilder.swift</c>).
/// </summary>
public static class Ma2PushRequestBuilder
{
    /// <summary>The target's persisted name when usable, else one derived from the clip's
    /// resolved name (#686).</summary>
    public static string ResolvedSequenceName(MediaItem item, Ma2PushTarget target) =>
        Ma2Name.SequenceName(target.SequenceName, item.ResolvedName, target.SequenceSlot);

    /// <summary>The cues a push sends: type-filtered copies with names and notes that
    /// grandMA2 accepts and shows (#908).</summary>
    internal static List<Cue> SentCues(MediaItem item, Ma2PushTarget target) =>
        Ma2CueTypeFilter.Cues(item.Cues, target.IncludedTypeIds).Select(cue =>
        {
            var sent = cue.DeepClone();
            sent.Name = Ma2Name.CueText(cue.Name);
            sent.Notes = Ma2Name.Note(cue.Notes);
            return sent;
        }).ToList();

    /// <summary>The FTP-era XML plan (retained for the plugin export).</summary>
    public static Ma2PushOutcome<Ma2PushPlan> Outcome(
        MediaItem item,
        Ma2PushTarget target,
        SmpteFramerate framerate,
        string showfile,
        string datetime)
    {
        var cues = SentCues(item, target);
        var issues = Ma2PushPreflight.Validate(cues);
        if (issues.Count > 0)
        {
            return Ma2PushOutcome<Ma2PushPlan>.Blocked(issues);
        }

        var lengthFrames = item.StartTimecodeFrames + (int)Math.Ceiling(item.Media.Duration * framerate.FramesPerSecond());
        var sequenceName = ResolvedSequenceName(item, target);
        return Ma2PushOutcome<Ma2PushPlan>.ReadyWith(Ma2PushPlanner.Plan(cues, target, new Ma2PushRequest
        {
            SequenceName = sequenceName,
            TimecodeName = $"{sequenceName} TC",
            StartTimecodeFrames = item.StartTimecodeFrames,
            LengthFrames = lengthFrames,
            Framerate = framerate,
            Showfile = showfile,
            Datetime = datetime
        }));
    }

    /// <summary>Approach A (#683): the telnet command list (no XML, no FTP).</summary>
    public static Ma2PushOutcome<IReadOnlyList<string>> CommandOutcome(MediaItem item, Ma2PushTarget target, SmpteFramerate framerate)
    {
        var cues = SentCues(item, target);
        var issues = Ma2PushPreflight.Validate(cues);
        if (issues.Count > 0)
        {
            return Ma2PushOutcome<IReadOnlyList<string>>.Blocked(issues);
        }

        return Ma2PushOutcome<IReadOnlyList<string>>.ReadyWith(Ma2CommandPlanner.Commands(
            cues, target, ResolvedSequenceName(item, target), item.StartTimecodeFrames, framerate));
    }

    /// <summary>Approach C (#683): the XML plan wrapped into a Lua plugin.</summary>
    public static Ma2PushOutcome<Ma2PluginBundle> PluginOutcome(
        MediaItem item,
        Ma2PushTarget target,
        SmpteFramerate framerate,
        string datetime)
    {
        var outcome = Outcome(item, target, framerate, "OnlyCue", datetime);
        return outcome.Ready is { } plan
            ? Ma2PushOutcome<Ma2PluginBundle>.ReadyWith(Ma2PluginGenerator.Bundle(
                plan, Ma2Name.PluginName(ResolvedSequenceName(item, target), item.ResolvedName, target.SequenceSlot), datetime))
            : Ma2PushOutcome<Ma2PluginBundle>.Blocked(outcome.Issues);
    }
}

/// <summary>One song's pre-built telnet command list for the batch push.
/// Mirrors Swift <c>MA2BatchPushRunner.SongCommands</c>.</summary>
public sealed record Ma2SongCommands(Guid ItemId, string Name, IReadOnlyList<string> Commands);

/// <summary>
/// Turns the batch sheet's selected songs into per-song command lists (#765).
/// For each selection it first persists the auto-fill numbers (#763) through the
/// undo seam — one undo group for the batch — then builds the commands from the
/// song's type-filtered, now-numbered cues. Songs with no cues after the filter
/// are skipped. Mirrors Swift <c>MA2BatchPushPlan</c>
/// (<c>OnlyCue/MA2/MA2BatchPushPlan.swift</c>).
/// </summary>
public static class Ma2BatchPushPlan
{
    public sealed record Selection(Guid ItemId, Ma2PushTarget Target);

    public static List<Ma2SongCommands> Build(
        IReadOnlyList<Selection> selections,
        CueListDocument document,
        UndoManager? undoManager,
        SmpteFramerate framerate)
    {
        undoManager?.BeginUndoGrouping();
        foreach (var selection in selections)
        {
            Ma2AutoFillCommand.AutoFillCueNumbers(selection.ItemId, document, undoManager);
        }

        undoManager?.EndUndoGrouping();

        var result = new List<Ma2SongCommands>();
        foreach (var selection in selections)
        {
            if (document.Model.Items.FirstOrDefault(item => item.Id == selection.ItemId) is not { } item)
            {
                continue;
            }

            var cues = Ma2PushRequestBuilder.SentCues(item, selection.Target);
            if (cues.Count == 0)
            {
                continue;
            }

            var name = Ma2PushRequestBuilder.ResolvedSequenceName(item, selection.Target);
            var commands = Ma2CommandPlanner.Commands(cues, selection.Target, name, item.StartTimecodeFrames, framerate);
            result.Add(new Ma2SongCommands(item.Id, name, commands));
        }

        return result;
    }
}

/// <summary>
/// Minimal port of Swift <c>CueCommands.autoFillCueNumbers</c>
/// (<c>OnlyCue/Commands/CueCommands+AutoFill.swift</c>): replaces one item's cues
/// with the auto-filled set, registering the inverse for undo/redo.
/// </summary>
/// <remarks>Lives here only until the ported <c>CueCommands</c> family lands
/// (owned by another work package); <see cref="Ma2BatchPushPlan"/> should then
/// call that instead.</remarks>
internal static class Ma2AutoFillCommand
{
    public static void AutoFillCueNumbers(Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (document.Model.Items.FirstOrDefault(item => item.Id == itemId) is not { } item)
        {
            return;
        }

        var assignments = CueNumberAutoFill.Assignments(item.Cues);
        if (assignments.Count == 0)
        {
            return;
        }

        var filled = item.Cues.Select(cue =>
        {
            var copy = cue.DeepClone();
            if (assignments.TryGetValue(cue.Id, out var number))
            {
                copy.CueNumber = number;
            }

            return copy;
        }).ToList();
        SetCues(filled, itemId, document, undoManager);
    }

    private static void SetCues(List<Cue> cues, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (document.Model.Items.FirstOrDefault(item => item.Id == itemId) is not { } item)
        {
            return;
        }

        undoManager?.BeginUndoGrouping();
        try
        {
            var before = item.Cues;
            item.Cues = cues;
            document.NotifyChanged();
            undoManager?.RegisterUndo(() => SetCues(before, itemId, document, undoManager));
            undoManager?.SetActionName("Auto-number Cues");
        }
        finally
        {
            undoManager?.EndUndoGrouping();
        }
    }
}
