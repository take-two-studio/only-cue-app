using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using static OnlyCue.Core.Tests.PresentationLogic.Fixtures;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports the stepping cases of <c>OnlyCueTests/MediaItemTests.swift</c>, the
/// stepping / GO cases of <c>OnlyCueTests/MediaItemTypeFilterTests.swift</c>,
/// and <c>OnlyCueTests/MediaItemShowGoTests.swift</c> — the Swift
/// <c>MediaItem.cue(steppingFrom:)</c> / <c>showGoDecision</c> extension the
/// Mini Player model and its GO / step actions are built on.
/// </summary>
public sealed class PlayheadSteppingTests
{
    private static MediaItem MakeItem(params double[] times) => Item(times.Select(time => Cue(time)));

    private static double? Step(MediaItem item, double from, PlayheadStep direction, Guid? typeId = null) =>
        PlayheadStepping.Cue(item, from, direction, typeId)?.Time;

    // MARK: - .previous

    [Fact]
    public void Previous_FromMidCue_ReturnsCueBeforeTheActiveOne()
    {
        Assert.Equal(5, Step(MakeItem(5, 10, 15), 12, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_IsIndependentOfPositionWithinTheCue()
    {
        var item = MakeItem(5, 10, 15);
        Assert.Equal(Step(item, 12, PlayheadStep.Previous), Step(item, 10, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_InsideFirstCue_ReturnsNull()
    {
        Assert.Null(Step(MakeItem(5, 10, 15), 7, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_PastTheLastCue_ReturnsTheSecondToLast()
    {
        Assert.Equal(10, Step(MakeItem(5, 10, 15), 20, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_SingleCueClip_IsAlwaysNull()
    {
        var item = MakeItem(5);
        Assert.Null(Step(item, 0, PlayheadStep.Previous));
        Assert.Null(Step(item, 99, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_ReturnsNullWhenPlayheadBeforeFirstCue()
    {
        Assert.Null(Step(MakeItem(5, 10, 15), 0, PlayheadStep.Previous));
    }

    [Fact]
    public void Previous_SkipsCueAtExactPlayheadTime()
    {
        Assert.Equal(5, Step(MakeItem(5, 10, 15), 10, PlayheadStep.Previous));
    }

    // MARK: - .next

    [Fact]
    public void Next_ReturnsFirstCueStrictlyAfterCurrentTime()
    {
        Assert.Equal(15, Step(MakeItem(5, 10, 15), 12, PlayheadStep.Next));
    }

    [Fact]
    public void Next_ReturnsNullWhenPlayheadAtOrAfterLastCue()
    {
        var item = MakeItem(5, 10, 15);
        Assert.Null(Step(item, 15, PlayheadStep.Next));
        Assert.Null(Step(item, 20, PlayheadStep.Next));
    }

    [Fact]
    public void Next_SkipsCueAtExactPlayheadTime()
    {
        Assert.Equal(15, Step(MakeItem(5, 10, 15), 10, PlayheadStep.Next));
    }

    [Fact]
    public void EmptyCues_ReturnNullForBothDirections()
    {
        var item = MakeItem();
        Assert.Null(Step(item, 5, PlayheadStep.Previous));
        Assert.Null(Step(item, 5, PlayheadStep.Next));
    }

    // MARK: - Type filter (#657)

    private static readonly Guid TypeA = Guid.NewGuid();
    private static readonly Guid TypeB = Guid.NewGuid();

    /// <summary>Cues: A@1, B@2, A@3, B@5.</summary>
    private static MediaItem Mixed() => Item([Cue(1, TypeA), Cue(2, TypeB), Cue(3, TypeA), Cue(5, TypeB)]);

    [Fact]
    public void StepNext_Type_SkipsOtherTypes()
    {
        Assert.Equal(3, Step(Mixed(), 1, PlayheadStep.Next, TypeA));
    }

    [Fact]
    public void StepNext_Null_WalksAll()
    {
        Assert.Equal(2, Step(Mixed(), 1, PlayheadStep.Next));
    }

    [Fact]
    public void StepPrev_Type_SkipsOtherTypes()
    {
        Assert.Equal(2, Step(Mixed(), 6, PlayheadStep.Previous, TypeB));
    }

    [Fact]
    public void StepPrev_Type_InsideFirstMatchingCue_ReturnsNull()
    {
        Assert.Null(Step(Mixed(), 4, PlayheadStep.Previous, TypeB));
    }

    [Fact]
    public void Go_Type_SeeksNextMatchingType()
    {
        Assert.Equal(ShowGoDecision.SeekAndPlay(3), PlayheadStepping.ShowGoDecision(Mixed(), 1, TypeA));
    }

    [Fact]
    public void Go_Type_PastLastMatching_NoOp()
    {
        Assert.Equal(ShowGoDecision.NoOp, PlayheadStepping.ShowGoDecision(Mixed(), 4, TypeA));
    }

    // MARK: - MediaItemShowGoTests

    [Fact]
    public void Go_SeeksAndPlaysNextCueAfterPlayhead()
    {
        Assert.Equal(ShowGoDecision.SeekAndPlay(10), PlayheadStepping.ShowGoDecision(MakeItem(5, 10, 20), 7));
    }

    [Fact]
    public void Go_BeforeFirstCue_SeeksFirst()
    {
        Assert.Equal(ShowGoDecision.SeekAndPlay(5), PlayheadStepping.ShowGoDecision(MakeItem(5, 10), 0));
    }

    [Fact]
    public void Go_PastLastCue_NoOp()
    {
        Assert.Equal(ShowGoDecision.NoOp, PlayheadStepping.ShowGoDecision(MakeItem(5, 10), 12));
    }

    [Fact]
    public void Go_EmptyCues_NoOp()
    {
        Assert.Equal(ShowGoDecision.NoOp, PlayheadStepping.ShowGoDecision(MakeItem(), 0));
    }

    [Fact]
    public void Go_CueExactlyAtPlayhead_IsSkipped()
    {
        Assert.Equal(ShowGoDecision.SeekAndPlay(10), PlayheadStepping.ShowGoDecision(MakeItem(5, 10), 5));
    }
}
