using System.Text;
using System.Text.Json;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/MediaItemTests.swift</c>, <c>MediaItemShowGoTests</c>,
/// <c>MediaItemTypeFilterTests</c>, <c>MediaItemResolvedNameTests</c>,
/// <c>MediaItemSourceAudioTests</c> and <c>MediaItemRememberedLTCTests</c>.
/// </summary>
public sealed class MediaItemTests
{
    private static MediaItem ItemWithCueTimes(params double[] times) =>
        Item(name: "fixture.wav", duration: 100, cues: times.Select(time => Cue(time, number: 1.0, name: "Cue")));

    // MARK: - .previous

    [Fact]
    public void CueSteppingPrevious_FromMidCue_ReturnsCueBeforeTheActiveOne()
    {
        Assert.Equal(5, ItemWithCueTimes(5, 10, 15).CueSteppingFrom(12, PlayheadStep.Previous)?.Time);
    }

    [Fact]
    public void CueSteppingPrevious_IsIndependentOfPositionWithinTheCue()
    {
        var item = ItemWithCueTimes(5, 10, 15);
        Assert.Equal(
            item.CueSteppingFrom(12, PlayheadStep.Previous)?.Time,
            item.CueSteppingFrom(10, PlayheadStep.Previous)?.Time);
    }

    [Fact]
    public void CueSteppingPrevious_InsideFirstCue_ReturnsNull()
    {
        Assert.Null(ItemWithCueTimes(5, 10, 15).CueSteppingFrom(7, PlayheadStep.Previous));
    }

    [Fact]
    public void CueSteppingPrevious_PastTheLastCue_ReturnsTheSecondToLast()
    {
        Assert.Equal(10, ItemWithCueTimes(5, 10, 15).CueSteppingFrom(20, PlayheadStep.Previous)?.Time);
    }

    [Fact]
    public void CueSteppingPrevious_SingleCueClip_IsAlwaysNull()
    {
        var item = ItemWithCueTimes(5);
        Assert.Null(item.CueSteppingFrom(0, PlayheadStep.Previous));
        Assert.Null(item.CueSteppingFrom(99, PlayheadStep.Previous));
    }

    [Fact]
    public void CueSteppingPrevious_ReturnsNullWhenPlayheadBeforeFirstCue()
    {
        Assert.Null(ItemWithCueTimes(5, 10, 15).CueSteppingFrom(0, PlayheadStep.Previous));
    }

    [Fact]
    public void CueSteppingPrevious_SkipsCueAtExactPlayheadTime()
    {
        Assert.Equal(5, ItemWithCueTimes(5, 10, 15).CueSteppingFrom(10, PlayheadStep.Previous)?.Time);
    }

    // MARK: - .next

    [Fact]
    public void CueSteppingNext_ReturnsFirstCueStrictlyAfterCurrentTime()
    {
        Assert.Equal(15, ItemWithCueTimes(5, 10, 15).CueSteppingFrom(12, PlayheadStep.Next)?.Time);
    }

    [Fact]
    public void CueSteppingNext_ReturnsNullWhenPlayheadAtOrAfterLastCue()
    {
        var item = ItemWithCueTimes(5, 10, 15);
        Assert.Null(item.CueSteppingFrom(15, PlayheadStep.Next));
        Assert.Null(item.CueSteppingFrom(20, PlayheadStep.Next));
    }

    [Fact]
    public void CueSteppingNext_SkipsCueAtExactPlayheadTime()
    {
        Assert.Equal(15, ItemWithCueTimes(5, 10, 15).CueSteppingFrom(10, PlayheadStep.Next)?.Time);
    }

    [Fact]
    public void CueStepping_EmptyCues_ReturnsNullForBothDirections()
    {
        var item = ItemWithCueTimes();
        Assert.Null(item.CueSteppingFrom(5, PlayheadStep.Previous));
        Assert.Null(item.CueSteppingFrom(5, PlayheadStep.Next));
    }

    // MARK: - activeCue(at:)

    [Fact]
    public void ActiveCue_ReturnsLatestCueAtOrBeforePlayhead() =>
        Assert.Equal(10, ItemWithCueTimes(5, 10, 15).ActiveCue(12)?.Time);

    [Fact]
    public void ActiveCue_ReturnsNullWhenPlayheadBeforeFirstCue() =>
        Assert.Null(ItemWithCueTimes(5, 10, 15).ActiveCue(0));

    [Fact]
    public void ActiveCue_ReturnsCueAtExactPlayheadTime() =>
        Assert.Equal(10, ItemWithCueTimes(5, 10, 15).ActiveCue(10)?.Time);

    [Fact]
    public void ActiveCue_ReturnsLastCueWhenPlayheadAfterAll() =>
        Assert.Equal(15, ItemWithCueTimes(5, 10, 15).ActiveCue(999)?.Time);

    [Fact]
    public void ActiveCue_EmptyCues_ReturnsNull() =>
        Assert.Null(ItemWithCueTimes().ActiveCue(5));

    // MARK: - Show-mode GO (#645)

    [Fact]
    public void Go_SeeksAndPlaysNextCueAfterPlayhead() =>
        Assert.Equal(GoDecision.SeekAndPlay(10), ItemWithCueTimes(5, 10, 20).ShowGoDecision(7));

    [Fact]
    public void Go_BeforeFirstCue_SeeksFirst() =>
        Assert.Equal(GoDecision.SeekAndPlay(5), ItemWithCueTimes(5, 10).ShowGoDecision(0));

    [Fact]
    public void Go_PastLastCue_NoOp() =>
        Assert.Equal(GoDecision.NoOp, ItemWithCueTimes(5, 10).ShowGoDecision(12));

    [Fact]
    public void Go_EmptyCues_NoOp() =>
        Assert.Equal(GoDecision.NoOp, ItemWithCueTimes().ShowGoDecision(0));

    [Fact]
    public void Go_CueExactlyAtPlayhead_IsSkipped() =>
        Assert.Equal(GoDecision.SeekAndPlay(10), ItemWithCueTimes(5, 10).ShowGoDecision(5));

    // MARK: - Type filter (#657)

    private static readonly Guid TypeA = Guid.NewGuid();
    private static readonly Guid TypeB = Guid.NewGuid();

    /// <summary>Cues: A@1, B@2, A@3, B@5.</summary>
    private static MediaItem Mixed() =>
        Item(duration: 100, cues: [Cue(1, TypeA), Cue(2, TypeB), Cue(3, TypeA), Cue(5, TypeB)]);

    [Fact]
    public void StepNext_Type_SkipsOtherTypes() =>
        Assert.Equal(3, Mixed().CueSteppingFrom(1, PlayheadStep.Next, TypeA)?.Time);

    [Fact]
    public void StepNext_Null_WalksAll() =>
        Assert.Equal(2, Mixed().CueSteppingFrom(1, PlayheadStep.Next, null)?.Time);

    [Fact]
    public void StepPrev_Type_SkipsOtherTypes() =>
        Assert.Equal(2, Mixed().CueSteppingFrom(6, PlayheadStep.Previous, TypeB)?.Time);

    [Fact]
    public void StepPrev_Type_InsideFirstMatchingCue_ReturnsNull() =>
        Assert.Null(Mixed().CueSteppingFrom(4, PlayheadStep.Previous, TypeB));

    [Fact]
    public void Go_Type_SeeksNextMatchingType() =>
        Assert.Equal(GoDecision.SeekAndPlay(3), Mixed().ShowGoDecision(1, TypeA));

    [Fact]
    public void Go_Type_PastLastMatching_NoOp() =>
        Assert.Equal(GoDecision.NoOp, Mixed().ShowGoDecision(4, TypeA));

    [Fact]
    public void ActiveCue_Type_LatestMatchingAtOrBefore() =>
        Assert.Equal(2, Mixed().ActiveCue(4, TypeB)?.Time);

    [Fact]
    public void ActiveCue_Null_WalksAll() =>
        Assert.Equal(3, Mixed().ActiveCue(4, null)?.Time);

    // MARK: - resolvedName

    private static MediaItem Named(string displayName, string? alternateName)
    {
        var item = Item(name: displayName);
        item.AlternateName = alternateName;
        return item;
    }

    [Fact]
    public void ResolvedName_ReturnsFileBasename_WhenAlternateIsNull() =>
        Assert.Equal("track.wav", Named("track.wav", null).ResolvedName);

    [Fact]
    public void ResolvedName_ReturnsFileBasename_WhenAlternateIsEmpty() =>
        Assert.Equal("track.wav", Named("track.wav", "").ResolvedName);

    [Fact]
    public void ResolvedName_ReturnsFileBasename_WhenAlternateIsWhitespace() =>
        Assert.Equal("track.wav", Named("track.wav", "   \n\t").ResolvedName);

    [Fact]
    public void ResolvedName_ReturnsTrimmedAlternate_WhenSet() =>
        Assert.Equal("Opening", Named("track.wav", "  Opening  ").ResolvedName);

    [Fact]
    public void AlternateName_DefaultsToNull() => Assert.Null(Item().AlternateName);

    // MARK: - playsOriginalSourceAudio (#715)

    [Fact]
    public void PlaysOriginalSourceAudio_DefaultIsFalse() => Assert.False(Item().PlaysOriginalSourceAudio);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlaysOriginalSourceAudio_RoundTrips(bool value)
    {
        var item = Item();
        item.PlaysOriginalSourceAudio = value;

        Assert.Equal(value, RoundTrip(item).PlaysOriginalSourceAudio);
    }

    [Fact]
    public void PlaysOriginalSourceAudio_MissingKeyDefaultsFalse()
    {
        const string json = """
            {
              "id": "AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA",
              "media": {"displayName":"x.wav","kind":"audio","duration":60,"bookmarkData":"AQID"},
              "cues": [],
              "startTimecodeFrames": 0,
              "ltcMuted": false,
              "alternateName": null,
              "lyrics": {"offsetSeconds": 0, "lines": []}
            }
            """;

        var decoded = JsonSerializer.Deserialize<MediaItem>(json, CuelistJson.Options)!;

        Assert.False(decoded.PlaysOriginalSourceAudio);
    }

    // MARK: - rememberedLTC (#754)

    private static StripedTimecodeTrack Track() => new()
    {
        AnchorTimecode = Timecode.FromFrameCount(108_000, SmpteFramerate.Fps30),
        AnchorPlaybackSeconds = 3,
        LtcChannel = 1
    };

    [Fact]
    public void RoundTripsWithRememberedLtc()
    {
        var item = Item();
        item.RememberedLtc = Track();

        Assert.True(RoundTrip(item).RememberedLtc?.ValueEquals(Track()));
    }

    [Fact]
    public void RememberedLtc_MissingKey_DecodesAsNull()
    {
        var json = JsonSerializer.Serialize(Item(), CuelistJson.Options);

        Assert.DoesNotContain("rememberedLTC", json, StringComparison.Ordinal);
        Assert.Null(JsonSerializer.Deserialize<MediaItem>(json, CuelistJson.Options)!.RememberedLtc);
    }

    private static MediaItem RoundTrip(MediaItem item) =>
        JsonSerializer.Deserialize<MediaItem>(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(item, CuelistJson.Options)),
            CuelistJson.Options)!;
}
