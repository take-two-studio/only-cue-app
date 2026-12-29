using System.Text.Json;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Settings;
using static OnlyCue.Core.Tests.ShowControl.Ma2.Ma2TestFixtures;

namespace OnlyCue.Core.Tests.ShowControl.Ma2;

/// <summary>Ports <c>MA2ExecutorFieldTests.swift</c>.</summary>
public sealed class Ma2ExecutorFieldTests
{
    [Fact]
    public void ParsesPageDotNumber()
    {
        var executor = Ma2ExecutorField.Parse("2.7");
        Assert.Equal(2, executor?.Page);
        Assert.Equal(7, executor?.Number);
    }

    [Fact]
    public void BlankOrWhitespace_IsUnassigned()
    {
        Assert.Null(Ma2ExecutorField.Parse(""));
        Assert.Null(Ma2ExecutorField.Parse("   "));
    }

    [Fact]
    public void MalformedOrNonPositive_IsUnassigned()
    {
        Assert.Null(Ma2ExecutorField.Parse("1"));
        Assert.Null(Ma2ExecutorField.Parse("1.2.3"));
        Assert.Null(Ma2ExecutorField.Parse("a.b"));
        Assert.Null(Ma2ExecutorField.Parse("0.1"));
        Assert.Null(Ma2ExecutorField.Parse("1.0"));
    }

    [Fact]
    public void SurroundingSpaces_AreTrimmed() => Assert.Equal((3, 4), Ma2ExecutorField.Parse("  3.4 "));

    [Fact]
    public void Text_RoundTrips()
    {
        Assert.Equal("1.3", Ma2ExecutorField.Text(1, 3));
        Assert.Equal("", Ma2ExecutorField.Text(null, null));
        Assert.Equal("", Ma2ExecutorField.Text(1, null));
    }
}

/// <summary>Ports <c>MA2ConnectionSettingsTests.swift</c>, plus the host/port store
/// that stands in for the two <c>@AppStorage</c> properties.</summary>
public sealed class Ma2ConnectionSettingsTests
{
    [Fact]
    public void AppStorageKeys_AndDefaults()
    {
        Assert.Equal("ma2Host", Ma2ConnectionSettings.HostKey);
        Assert.Equal("ma2Port", Ma2ConnectionSettings.PortKey);
        Assert.Equal(30000, Ma2ConnectionSettings.DefaultPort);
    }

    [Fact]
    public void Credentials_AreTheGrandMa2Defaults()
    {
        Assert.Equal("administrator", Ma2ConnectionSettings.Username);
        Assert.Equal("admin", Ma2ConnectionSettings.Password);
    }

    [Fact]
    public void Store_DefaultsToNoHostOnTheTelnetRemotePort()
    {
        var store = new Ma2ConnectionStore(new InMemorySettingsStore());
        Assert.Equal("", store.Host);
        Assert.Equal(30000, store.Port);
    }

    [Fact]
    public void Store_Persists()
    {
        var defaults = new InMemorySettingsStore();
        var store = new Ma2ConnectionStore(defaults);
        var changes = 0;
        store.Changed += (_, _) => changes++;
        store.Host = "10.0.0.2";
        store.Port = 30001;

        var reread = new Ma2ConnectionStore(defaults);
        Assert.Equal("10.0.0.2", reread.Host);
        Assert.Equal(30001, reread.Port);
        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData(30000, true)]
    [InlineData(1, true)]
    [InlineData(65535, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(65536, false)]
    public void IsValidPort_IsAPositiveUInt16(int port, bool valid) =>
        Assert.Equal(valid, Ma2ConnectionSettings.IsValidPort(port));
}

/// <summary>Ports <c>MA2PushTargetTests.swift</c> against the already-ported
/// <see cref="Ma2PushTarget"/> and the <c>.cuelist</c> JSON options.</summary>
public sealed class Ma2PushTargetTests
{
    private static T RoundTrip<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, CuelistJson.Options), CuelistJson.Options)!;

    private static void AssertSameTarget(Ma2PushTarget expected, Ma2PushTarget actual)
    {
        Assert.Equal(expected.SequenceSlot, actual.SequenceSlot);
        Assert.Equal(expected.TimecodeSlot, actual.TimecodeSlot);
        Assert.Equal(expected.ExecutorPage, actual.ExecutorPage);
        Assert.Equal(expected.ExecutorNumber, actual.ExecutorNumber);
        Assert.Equal(expected.TimecodeCommand, actual.TimecodeCommand);
        Assert.Equal(expected.IncludedTypeIds, actual.IncludedTypeIds);
        Assert.Equal(expected.SequenceName, actual.SequenceName);
    }

    [Fact]
    public void CodableRoundTrip()
    {
        var target = Target(101, 7, 1, 101, includedTypeIds: [Guid.NewGuid()]);
        AssertSameTarget(target, RoundTrip(target));
    }

    [Fact]
    public void TimecodeCommand_RawValues_AreStable()
    {
        Assert.Equal("\"go\"", JsonSerializer.Serialize(Ma2TimecodeCommand.Go, CuelistJson.Options));
        Assert.Equal("\"goto\"", JsonSerializer.Serialize(Ma2TimecodeCommand.Goto, CuelistJson.Options));
    }

    [Fact]
    public void MediaItem_Ma2PushTarget_DefaultsToNull_AndRoundTrips()
    {
        var item = Item("x.wav", []);
        Assert.Null(item.Ma2PushTarget);

        item.Ma2PushTarget = Target(5, 5, 1, 15, Ma2TimecodeCommand.Go);
        AssertSameTarget(item.Ma2PushTarget, RoundTrip(item).Ma2PushTarget!);
    }

    [Fact]
    public void AllOnes_IsValid() => Assert.True(Target(1, 1, 1, 1).IsValid);

    [Fact]
    public void ZeroOrNegativeComponents_AreInvalid()
    {
        Assert.False(Target(0, 1, 1, 1).IsValid);
        Assert.False(Target(1, 0, 1, 1).IsValid);
        Assert.False(Target(1, 1, -1, 1).IsValid);
        Assert.False(Target(1, 1, 1, 0).IsValid);
    }

    [Fact]
    public void UnassignedExecutor_IsValid() => Assert.True(Target(1, 1, null, null).IsValid);

    [Fact]
    public void HalfSetExecutor_IsInvalid()
    {
        Assert.False(Target(1, 1, 1, null).IsValid);
        Assert.False(Target(1, 1, null, 1).IsValid);
    }

    [Fact]
    public void ExecutorTuple_ReflectsAssignment()
    {
        Assert.Null(Target(1, 1, null, null).Executor);
        Assert.Equal((2, 7), Target(1, 1, 2, 7).Executor);
    }

    [Fact]
    public void UnassignedExecutor_CodableRoundTrip()
    {
        var decoded = RoundTrip(Target(1, 1, null, null));
        Assert.Null(decoded.ExecutorPage);
        Assert.Null(decoded.ExecutorNumber);
    }

    [Fact]
    public void DecodesLegacyIntExecutor_AsAssigned()
    {
        const string json = """{"sequenceSlot":1,"timecodeSlot":1,"executorPage":3,"executorNumber":8,"timecodeCommand":"goto","includedTypeIDs":[]}""";
        var decoded = JsonSerializer.Deserialize<Ma2PushTarget>(json, CuelistJson.Options)!;
        Assert.Equal((3, 8), decoded.Executor);
    }

    [Fact]
    public void SequenceName_DefaultsNull_AndRoundTrips()
    {
        Assert.Null(Target().SequenceName);
        Assert.Equal("Opening", RoundTrip(Target(sequenceName: "Opening")).SequenceName);
    }

    [Fact]
    public void DecodesLegacyTargetWithoutSequenceName_AsNull()
    {
        const string json = """{"sequenceSlot":1,"timecodeSlot":1,"executorPage":1,"executorNumber":1,"timecodeCommand":"goto","includedTypeIDs":[]}""";
        Assert.Null(JsonSerializer.Deserialize<Ma2PushTarget>(json, CuelistJson.Options)!.SequenceName);
    }
}

/// <summary>Ports <c>MA2PushPreflightTests.swift</c>.</summary>
public sealed class Ma2PushPreflightTests
{
    [Fact]
    public void AllNumberedAndUnique_Passes() =>
        Assert.Empty(Ma2PushPreflight.Validate([Cue(1), Cue(1.5), Cue(2)]));

    [Fact]
    public void UnnumberedCues_Reported()
    {
        var bad1 = Cue(null, name: "Intro");
        var bad2 = Cue(null, name: "Chorus");
        Assert.Equal(
            [new Ma2PushPreflight.Issue.Unnumbered([bad1, bad2])],
            Ma2PushPreflight.Validate([Cue(1), bad1, bad2]));
    }

    [Fact]
    public void DuplicateNumbers_ReportedPerNumber()
    {
        var dupA1 = Cue(3, name: "A");
        var dupA2 = Cue(3, name: "B");
        Assert.Equal(
            [new Ma2PushPreflight.Issue.DuplicateNumber(3, [dupA1, dupA2])],
            Ma2PushPreflight.Validate([Cue(1), dupA1, dupA2]));
    }

    [Fact]
    public void DuplicateDetection_UsesThousandths_NotExactDoubles()
    {
        var dup1 = Cue(1.0001, name: "A");
        var dup2 = Cue(1.0004, name: "B");
        Assert.Equal(
            [new Ma2PushPreflight.Issue.DuplicateNumber(1, [dup1, dup2])],
            Ma2PushPreflight.Validate([dup1, dup2]));
    }

    [Fact]
    public void EmptyCueList_IsReported() =>
        Assert.Equal([new Ma2PushPreflight.Issue.NoCues()], Ma2PushPreflight.Validate([]));

    [Fact]
    public void IssuesAreOrderedStably()
    {
        var unnumbered = Cue(null, name: "X");
        var dup1 = Cue(2, name: "C");
        var dup2 = Cue(2, name: "D");
        Assert.Equal(
            [
                new Ma2PushPreflight.Issue.Unnumbered([unnumbered]),
                new Ma2PushPreflight.Issue.DuplicateNumber(2, [dup1, dup2])
            ],
            Ma2PushPreflight.Validate([dup1, unnumbered, dup2]));
    }

    [Fact]
    public void Describe_MatchesTheSheetCopy()
    {
        Assert.Equal("No cues match the current filter.", Ma2PushPreflight.Describe(new Ma2PushPreflight.Issue.NoCues()));
        Assert.Equal("2 cue(s) have no cue number.", Ma2PushPreflight.Describe(new Ma2PushPreflight.Issue.Unnumbered([Cue(null), Cue(null)])));
        Assert.Equal(
            "Cue number 1.5 is used by 2 cues.",
            Ma2PushPreflight.Describe(new Ma2PushPreflight.Issue.DuplicateNumber(1.5, [Cue(1.5), Cue(1.5)])));
    }
}

/// <summary>Ports <c>MA2BatchPreflightTests.swift</c>.</summary>
public sealed class Ma2BatchPreflightTests
{
    private static Ma2BatchPreflight.Song Song(Guid? itemId, IReadOnlyList<Cue> cues, int slot, (int, int)? executor = null) =>
        new(itemId ?? Guid.NewGuid(), cues, [], Target(slot, 1, executor?.Item1, executor?.Item2));

    [Fact]
    public void UniqueSlotsAndExecutors_IsClear() =>
        Assert.True(Ma2BatchPreflight.Validate(
        [
            Song(null, [Cue(1)], 11, (1, 1)),
            Song(null, [Cue(1)], 12, (1, 2))
        ]).IsClear);

    [Fact]
    public void DuplicateSequenceSlot_IsFlagged()
    {
        Guid idA = Guid.NewGuid(), idB = Guid.NewGuid();
        var result = Ma2BatchPreflight.Validate([Song(idA, [Cue(1)], 12), Song(idB, [Cue(1)], 12)]);
        Assert.False(result.IsClear);
        Assert.Equal([new Ma2BatchPreflight.CrossIssue.DuplicateSequenceSlot(12, [idA, idB])], result.Cross);
    }

    [Fact]
    public void DuplicateAssignedExecutor_IsFlagged()
    {
        Guid idA = Guid.NewGuid(), idB = Guid.NewGuid();
        var result = Ma2BatchPreflight.Validate([Song(idA, [Cue(1)], 11, (1, 5)), Song(idB, [Cue(1)], 12, (1, 5))]);
        Assert.Equal([new Ma2BatchPreflight.CrossIssue.DuplicateExecutor(1, 5, [idA, idB])], result.Cross);
    }

    [Fact]
    public void BlankExecutorsDoNotCollide() =>
        Assert.True(Ma2BatchPreflight.Validate([Song(null, [Cue(1)], 11), Song(null, [Cue(1)], 12)]).IsClear);

    [Fact]
    public void PerSongDuplicateNumber_SurfacesForThatSong()
    {
        var idA = Guid.NewGuid();
        Cue[] dupes = [Cue(1, time: 0), Cue(1, time: 1)];
        var result = Ma2BatchPreflight.Validate([Song(idA, dupes, 11)]);
        Assert.False(result.IsClear);
        Assert.Equal(idA, result.PerSong[0].ItemId);
        Assert.Equal([new Ma2PushPreflight.Issue.DuplicateNumber(1, dupes)], result.PerSong[0].Issues);
    }

    [Fact]
    public void AutoFillableGap_IsNotFlaggedUnnumbered() =>
        Assert.True(Ma2BatchPreflight.Validate([Song(null, [Cue(1, 0), Cue(null, 1), Cue(3, 2)], 11)]).IsClear);

    [Fact]
    public void AutoFillPreview_DoesNotMutateTheCues()
    {
        var gap = Cue(null, 1);
        Ma2BatchPreflight.Validate([Song(null, [Cue(1, 0), gap, Cue(3, 2)], 11)]);
        Assert.Null(gap.CueNumber);
    }
}

/// <summary>Ports <c>MA2PushRequestBuilderTests.swift</c>.</summary>
public sealed class Ma2PushRequestBuilderTests
{
    private readonly Guid _typeA = Guid.NewGuid();
    private readonly Guid _typeB = Guid.NewGuid();

    private Cue TypedCue(double? number, Guid typeId, double time = 0) => Cue(number, time, typeId, name: "");

    private static MediaItem SongItem(IEnumerable<Cue> cues, int startTimecodeFrames = 0) =>
        Item("song.wav", cues, duration: 120.5, startTimecodeFrames: startTimecodeFrames, alternateName: "Opening");

    private static Ma2PushTarget SongTarget(IEnumerable<Guid>? includedTypeIds = null) =>
        Target(18, 3, 2, 3, includedTypeIds: includedTypeIds);

    private static Ma2PushOutcome<Ma2PushPlan> Outcome(MediaItem item, Ma2PushTarget target) =>
        Ma2PushRequestBuilder.Outcome(item, target, SmpteFramerate.Fps30, "MyShow", "2026-07-19T12:00:00");

    [Fact]
    public void Ready_UsesResolvedName_AndFilteredCues()
    {
        var included = TypedCue(1, _typeA, 2);
        var excluded = TypedCue(2, _typeB, 5);

        var plan = Outcome(SongItem([included, excluded]), SongTarget([_typeA])).Ready;

        Assert.NotNull(plan);
        Assert.Contains("Label Sequence 18 \"Opening\"", plan.Commands);
        Assert.Contains("Label Timecode 3 \"Opening TC\"", plan.Commands);
        Assert.Contains("<Number number=\"1\"", plan.SequenceUpload.Xml, StringComparison.Ordinal);
        Assert.DoesNotContain("<Number number=\"2\"", plan.SequenceUpload.Xml, StringComparison.Ordinal);
    }

    [Fact]
    public void LengthFrames_IsStartPlusDurationCeil()
    {
        // 120.5 s at 30 FPS = 3615 frames; start offset 100 → 3715.
        var plan = Outcome(SongItem([TypedCue(1, _typeA)], startTimecodeFrames: 100), SongTarget()).Ready;
        Assert.NotNull(plan);
        Assert.Contains("lenght=\"3715\"", plan.TimecodeUpload.Xml, StringComparison.Ordinal);
    }

    [Fact]
    public void PreflightIssues_Block()
    {
        var outcome = Outcome(SongItem([TypedCue(null, _typeA)]), SongTarget());
        Assert.True(outcome.IsBlocked);
        Assert.Single(outcome.Issues);
    }

    [Fact]
    public void FilterLeavingNoCues_BlocksWithNoCues() =>
        Assert.Equal(
            [new Ma2PushPreflight.Issue.NoCues()],
            Outcome(SongItem([TypedCue(1, _typeB)]), SongTarget([_typeA])).Issues);

    [Fact]
    public void CommandOutcome_Ready_ReturnsCommandList()
    {
        var item = SongItem([TypedCue(2, _typeA, 5), TypedCue(1, _typeA, 2)]);

        var commands = Ma2PushRequestBuilder.CommandOutcome(item, SongTarget(), SmpteFramerate.Fps30).Ready;

        Assert.NotNull(commands);
        Assert.Equal("Delete Sequence 18 /nc", commands[0]);
        Assert.Equal("Assign Sequence 18 At Exec 2.3", commands[^1]);
        Assert.Contains("Label Sequence 18 \"Opening\"", commands);
        var store1 = commands.ToList().IndexOf("Store Sequence 18 Cue 1 \"\" /nc");
        var store2 = commands.ToList().IndexOf("Store Sequence 18 Cue 2 \"\" /nc");
        Assert.True(store1 >= 0 && store2 >= 0);
        Assert.True(store1 < store2);
    }

    [Fact]
    public void CommandOutcome_Blocked_OnUnnumberedCue() =>
        Assert.True(Ma2PushRequestBuilder.CommandOutcome(SongItem([TypedCue(null, _typeA)]), SongTarget(), SmpteFramerate.Fps30).IsBlocked);

    [Fact]
    public void PluginOutcome_Ready_WrapsPlanInBundle()
    {
        var bundle = Ma2PushRequestBuilder.PluginOutcome(
            SongItem([TypedCue(1, _typeA, 2)]), SongTarget(), SmpteFramerate.Fps30, "2026-07-20T00:00:00").Ready;
        Assert.NotNull(bundle);
        Assert.Contains("name=\"Opening 18\"", bundle.ManifestXml, StringComparison.Ordinal);
        Assert.Contains("CMD('Label Sequence 18 \"Opening\"')", bundle.Lua, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginOutcome_Blocked_OnUnnumberedCue() =>
        Assert.True(Ma2PushRequestBuilder.PluginOutcome(SongItem([TypedCue(null, _typeA)]), SongTarget(), SmpteFramerate.Fps30, "d").IsBlocked);

    [Fact]
    public void ResolvedName_PrefersTargetSequenceName()
    {
        var named = SongTarget();
        named.SequenceName = "My Cues";
        var commands = Ma2PushRequestBuilder.CommandOutcome(SongItem([TypedCue(1, _typeA)]), named, SmpteFramerate.Fps30).Ready;
        Assert.NotNull(commands);
        Assert.Contains("Label Sequence 18 \"My Cues\"", commands);
    }

    [Fact]
    public void ResolvedName_SanitizesResolvedName_WhenTargetNameNull()
    {
        var commands = Ma2PushRequestBuilder.CommandOutcome(SongItem([TypedCue(1, _typeA)]), SongTarget(), SmpteFramerate.Fps30).Ready;
        Assert.NotNull(commands);
        Assert.Contains("Label Sequence 18 \"Opening\"", commands);
    }
}

/// <summary>Ports <c>MA2BatchPushPlanTests.swift</c>.</summary>
public sealed class Ma2BatchPushPlanTests
{
    [Fact]
    public void Build_PersistsAutoFill_AndBuildsCommandsPerSong()
    {
        var doc = CueListDocument.CreateNew();
        var songA = Item("A.wav", [Cue(1, 0), Cue(null, 1), Cue(3, 2)]);
        var songB = Item("B.wav", [Cue(1, 0)]);
        doc.Model.Items = [songA, songB];

        var result = Ma2BatchPushPlan.Build(
            [new(songA.Id, Target(11, 1, 1, 1)), new(songB.Id, Target(12, 1))],
            doc,
            undoManager: null,
            SmpteFramerate.Fps30);

        Assert.Equal(2, result.Count);
        Assert.Equal(2, doc.Model.Items.First(item => item.Id == songA.Id).Cues[1].CueNumber);
        Assert.Contains(result[0].Commands, command => command.Contains("At Exec 1.1", StringComparison.Ordinal));
        Assert.DoesNotContain(result[1].Commands, command => command.Contains("At Exec", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_SkipsSongWithNoCuesAfterFilter()
    {
        var doc = CueListDocument.CreateNew();
        var empty = Item("empty.wav", []);
        doc.Model.Items = [empty];
        Assert.Empty(Ma2BatchPushPlan.Build([new(empty.Id, Target(11, 1))], doc, null, SmpteFramerate.Fps30));
    }

    [Fact]
    public void Build_AutoFillIsOneUndoStep_AndUndoRestoresTheGap()
    {
        var doc = CueListDocument.CreateNew();
        var songA = Item("A.wav", [Cue(1, 0), Cue(null, 1), Cue(3, 2)]);
        var songB = Item("B.wav", [Cue(null, 0)]);
        doc.Model.Items = [songA, songB];
        var undo = new UndoManager();

        Ma2BatchPushPlan.Build([new(songA.Id, Target(11, 1)), new(songB.Id, Target(12, 1))], doc, undo, SmpteFramerate.Fps30);
        Assert.Equal(2, doc.Model.Items[0].Cues[1].CueNumber);
        Assert.Equal(1, doc.Model.Items[1].Cues[0].CueNumber);

        undo.Undo();

        Assert.Null(doc.Model.Items[0].Cues[1].CueNumber);
        Assert.Null(doc.Model.Items[1].Cues[0].CueNumber);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Build_UsesTheResolvedSequenceName()
    {
        var doc = CueListDocument.CreateNew();
        var song = Item("A.wav", [Cue(1, 0)], alternateName: "Opening");
        doc.Model.Items = [song];
        var result = Ma2BatchPushPlan.Build([new(song.Id, Target(11, 1))], doc, null, SmpteFramerate.Fps30);
        Assert.Equal("Opening", result[0].Name);
        Assert.Equal(song.Id, result[0].ItemId);
    }
}
