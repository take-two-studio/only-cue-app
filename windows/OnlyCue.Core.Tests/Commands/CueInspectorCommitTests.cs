using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>Mirrors <c>OnlyCueTests/CueInspectorCommitTests.swift</c> and the
/// <c>CueTempoCommit</c> half of <c>OnlyCueTests/CueTempoSheetTests.swift</c>
/// (the sheet half drives a SwiftUI view and is not ported).</summary>
public sealed class CueInspectorCommitTests
{
    private static FadeTime Split(double fadeIn, double fadeOut) => new() { FadeIn = fadeIn, FadeOut = fadeOut };

    [Fact]
    public void CommitFadeTime_ValidSplit_ReturnsParsed() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.Parsed(Split(1.0, 2.0)), CueInspectorCommit.CommitFadeTime("1/2", FadeTime.Zero));

    [Fact]
    public void CommitFadeTime_ValidSymmetric_ReturnsParsed() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.Parsed(FadeTime.Symmetric(1.5)), CueInspectorCommit.CommitFadeTime("1.5", FadeTime.Zero));

    [Fact]
    public void CommitFadeTime_Unchanged_ReturnsNoChange() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.NoChange, CueInspectorCommit.CommitFadeTime("1.5", FadeTime.Symmetric(1.5)));

    [Fact]
    public void CommitFadeTime_Invalid_ReturnsRevertToCanonical() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.Revert("1.5"), CueInspectorCommit.CommitFadeTime("abc", FadeTime.Symmetric(1.5)));

    [Fact]
    public void CommitFadeTime_InvalidWhenSplit_RevertsToSplitCanonical() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.Revert("1/2"), CueInspectorCommit.CommitFadeTime("abc", Split(1.0, 2.0)));

    [Fact]
    public void CommitFadeTime_Empty_ReturnsRevert() =>
        Assert.Equal(CueInspectorCommit.FadeOutcome.Revert("2"), CueInspectorCommit.CommitFadeTime("", FadeTime.Symmetric(2.0)));

    [Fact]
    public void FadeOutcome_Parsed_ExposesTheFade()
    {
        var outcome = CueInspectorCommit.CommitFadeTime("1/2", FadeTime.Zero);
        Assert.Equal(CueInspectorCommit.FadeOutcomeKind.Parsed, outcome.Kind);
        Assert.True(outcome.Fade?.ValueEquals(Split(1, 2)));
    }

    [Fact]
    public void CommitCueNumber_ValidNumber_ReturnsParsed() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Parsed(1.5), CueInspectorCommit.CommitCueNumber("1.5", 1.0));

    [Fact]
    public void CommitCueNumber_Unchanged_ReturnsNoChange() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.NoChange, CueInspectorCommit.CommitCueNumber("1.5", 1.5));

    [Fact]
    public void CommitCueNumber_Invalid_ReturnsRevertToInteger() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Revert("2"), CueInspectorCommit.CommitCueNumber("abc", 2.0));

    [Fact]
    public void CommitCueNumber_Invalid_ReturnsRevertToDecimal() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Revert("1.5"), CueInspectorCommit.CommitCueNumber("abc", 1.5));

    [Fact]
    public void CommitCueNumber_InvalidWhenNull_RevertsToEmpty() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Revert(""), CueInspectorCommit.CommitCueNumber("abc", null));

    [Fact]
    public void CommitCueNumber_NonFinite_Reverts() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Revert("2"), CueInspectorCommit.CommitCueNumber("inf", 2.0));

    [Fact]
    public void CommitCueNumber_EmptyWithExistingNumber_ReturnsCleared() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Cleared, CueInspectorCommit.CommitCueNumber("  ", 3.0));

    [Fact]
    public void CommitCueNumber_EmptyWhenAlreadyNull_ReturnsNoChange() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.NoChange, CueInspectorCommit.CommitCueNumber("", null));

    [Fact]
    public void CommitCueNumber_NegativeAllowed_ReturnsParsedAndValidatorDecidesFate() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Parsed(-1.0), CueInspectorCommit.CommitCueNumber("-1", 0.0));

    [Fact]
    public void CommitCueNumber_CurrentIsNullAndDraftIsNumber_ReturnsParsed() =>
        Assert.Equal(CueInspectorCommit.NumberOutcome.Parsed(1.5), CueInspectorCommit.CommitCueNumber("1.5", null));

    [Fact]
    public void CommitCueNumber_IgnoresTheCurrentCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal(CueInspectorCommit.NumberOutcome.Parsed(1.5), CueInspectorCommit.CommitCueNumber("1.5", null));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    // MARK: - Cue name (#786)

    [Fact]
    public void CommitCueName_Unchanged_CommitsNothing() => Assert.Null(CueInspectorCommit.CommitCueName("Verse", "Verse"));

    [Fact]
    public void CommitCueName_TrimsSurroundingWhitespace() => Assert.Equal("Chorus", CueInspectorCommit.CommitCueName("  Chorus  ", "Verse"));

    [Fact]
    public void CommitCueName_WhitespaceOnlyEdit_CommitsNothing() => Assert.Null(CueInspectorCommit.CommitCueName("  Verse  ", "Verse"));

    [Fact]
    public void CommitCueName_ClearingAName_CommitsAnEmptyString() => Assert.Equal("", CueInspectorCommit.CommitCueName("", "Verse"));

    [Fact]
    public void CommitCueName_TreatsWhitespaceAsEmpty() => Assert.Equal("", CueInspectorCommit.CommitCueName("   ", "Verse"));

    [Fact]
    public void CommitCueName_ClearingAnAlreadyEmptyName_CommitsNothing() => Assert.Null(CueInspectorCommit.CommitCueName("   ", ""));

    // MARK: - CueTempoCommit (CueTempoSheetTests)

    [Fact]
    public void TempoResolve_ParsesBothDrafts()
    {
        var result = CueTempoCommit.Resolve("120", "3", null, null);
        Assert.Equal(120, result.Bpm);
        Assert.Equal(3, result.BeatsPerBar);
    }

    [Fact]
    public void TempoResolve_EmptyBpm_ClearsBothValues()
    {
        var result = CueTempoCommit.Resolve("", "4", 120, 4);
        Assert.Null(result.Bpm);
        Assert.Null(result.BeatsPerBar);
    }

    [Fact]
    public void TempoResolve_InvalidBpm_RevertsToInitial()
    {
        var result = CueTempoCommit.Resolve("not-a-number", "4", 120, 4);
        Assert.Equal(120, result.Bpm);
        Assert.Equal(4, result.BeatsPerBar);
    }

    [Fact]
    public void TempoResolve_UnparseableBeats_FallsBackToInitial()
    {
        var result = CueTempoCommit.Resolve("100", "x", 120, 3);
        Assert.Equal(100, result.Bpm);
        Assert.Equal(3, result.BeatsPerBar);
    }

    [Fact]
    public void TempoResolve_NonFiniteBpm_RevertsToInitial()
    {
        Assert.Equal(120, CueTempoCommit.Resolve("inf", "4", 120, 4).Bpm);
    }

    [Fact]
    public void FormatDetectedBpm_RoundsToNearestInt()
    {
        Assert.Equal("127", CueTempoCommit.FormatDetectedBpm(127.4));
        Assert.Equal("128", CueTempoCommit.FormatDetectedBpm(127.6));
        Assert.Equal("128", CueTempoCommit.FormatDetectedBpm(127.5));
    }
}
