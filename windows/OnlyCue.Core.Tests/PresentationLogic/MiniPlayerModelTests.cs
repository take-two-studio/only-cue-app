using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using static OnlyCue.Core.Tests.PresentationLogic.Fixtures;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>Ports <c>OnlyCueTests/MiniPlayerModelTests.swift</c> and
/// <c>OnlyCueTests/MiniPlayerCueMarkerTests.swift</c>.</summary>
public sealed class MiniPlayerModelTests
{
    private readonly Guid _amberId = Guid.NewGuid();
    private readonly Guid _tealId = Guid.NewGuid();
    private readonly ProjectTimecodeSettings _settings = new() { Framerate = SmpteFramerate.Fps30 };

    private List<CuePointType> Types() =>
    [
        Type(_amberId, "Amber", "#FFA94D"),
        Type(_tealId, "Teal", "#4ECDC4")
    ];

    private MediaItem MakeItem(int startTimecodeFrames = 0) => Item(
        [
            Cue(10, _amberId, 1, "Lights Up"),
            Cue(30, _tealId, 2, "Verse 1"),
            Cue(60, _amberId, 3, "Chorus")
        ],
        duration: 120,
        startTimecodeFrames: startTimecodeFrames,
        displayName: "Dialogue — Scene 2.wav");

    private MiniPlayerModel Make(
        double currentTime,
        MediaItem? item,
        EditorMode editorMode = EditorMode.Cue,
        double duration = 0,
        Guid? showGoTypeId = null,
        List<CuePointType>? types = null) =>
        MiniPlayerModel.Make(currentTime, duration, item, _settings, types ?? Types(), editorMode, showGoTypeId);

    // MARK: - Empty state

    [Fact]
    public void NoMedia_IsEmptyWithZeroReadout()
    {
        var model = Make(0, null);
        Assert.True(model.IsEmpty);
        Assert.Equal("No media loaded", model.MediaName);
        Assert.Equal("00:00:00:00", model.Timecode);
        Assert.Equal("30 fps", model.FramerateLabel);
        Assert.Null(model.CurrentCue);
        Assert.Null(model.NextCue);
        Assert.False(model.ShowsGo);
    }

    // MARK: - Cue mode: current / next / timecode

    [Fact]
    public void CueMode_CurrentAndNextAndTimecode()
    {
        var model = Make(35, MakeItem());
        Assert.False(model.IsEmpty);
        Assert.Equal("Dialogue — Scene 2.wav", model.MediaName);
        Assert.Equal("00:00:35:00", model.Timecode);

        Assert.Equal(FadeTimeFormatting.FormatNumber(2), model.CurrentCue?.Number);
        Assert.Equal("Verse 1", model.CurrentCue?.Name);
        Assert.Equal("#4ECDC4", model.CurrentCue?.ColorHex);

        Assert.Equal(FadeTimeFormatting.FormatNumber(3), model.NextCue?.Cue.Number);
        Assert.Equal("Chorus", model.NextCue?.Cue.Name);
        Assert.Equal("#FFA94D", model.NextCue?.Cue.ColorHex);
        Assert.Equal(
            TransportBar.CountdownLabel(CountdownMode.Time, 25, null, SmpteFramerate.Fps30),
            model.NextCue?.Countdown);
        Assert.False(model.ShowsGo);
    }

    [Fact]
    public void Timecode_RespectsStartTimecodeFrames()
    {
        Assert.Equal("01:00:35:00", Make(35, MakeItem(startTimecodeFrames: 30 * 3600)).Timecode);
    }

    [Fact]
    public void BeforeFirstCue_NoCurrentButNextIsFirst()
    {
        var model = Make(2, MakeItem());
        Assert.Null(model.CurrentCue);
        Assert.Equal("Lights Up", model.NextCue?.Cue.Name);
    }

    [Fact]
    public void PastLastCue_NoNext()
    {
        var model = Make(90, MakeItem());
        Assert.Equal("Chorus", model.CurrentCue?.Name);
        Assert.Null(model.NextCue);
    }

    [Fact]
    public void CueWithoutNumber_HasNoNumber()
    {
        var item = Item([Cue(10, _amberId, number: null, name: "Unnumbered")], 120);
        Assert.Null(Make(12, item).CurrentCue?.Number);
    }

    // MARK: - Progress bar (#758)

    [Fact]
    public void Progress_And_LengthLabel()
    {
        var model = Make(30, MakeItem(), duration: 120);
        Assert.Equal(0.25, model.Progress, 4);
        Assert.Equal("02:00", model.LengthLabel);
    }

    [Fact]
    public void Progress_ClampsToOneWhenPastEnd()
    {
        Assert.Equal(1.0, Make(200, MakeItem(), duration: 120).Progress, 4);
    }

    [Fact]
    public void Progress_ZeroForZeroDuration()
    {
        Assert.Equal(0, Make(30, MakeItem(), duration: 0).Progress);
    }

    [Fact]
    public void LengthLabel_FormatsMinutesSeconds()
    {
        Assert.Equal("03:24", Make(0, MakeItem(), duration: 204).LengthLabel);
    }

    [Fact]
    public void Empty_ProgressZeroAndLengthZero()
    {
        var model = Make(0, null);
        Assert.Equal(0, model.Progress);
        Assert.Equal("00:00", model.LengthLabel);
    }

    // MARK: - Show mode: GO + type filter

    [Fact]
    public void ShowMode_ShowsGo()
    {
        Assert.True(Make(35, MakeItem(), EditorMode.Show).ShowsGo);
    }

    [Fact]
    public void ShowMode_TypeFilter_RestrictsCurrentAndNext()
    {
        var model = Make(35, MakeItem(), EditorMode.Show, showGoTypeId: _amberId);
        Assert.Equal("Lights Up", model.CurrentCue?.Name);
        Assert.Equal("#FFA94D", model.CurrentCue?.ColorHex);
        Assert.Equal("Chorus", model.NextCue?.Cue.Name);
    }

    [Fact]
    public void CueMode_IgnoresShowGoTypeId()
    {
        Assert.Equal("Verse 1", Make(35, MakeItem(), EditorMode.Cue, showGoTypeId: _amberId).CurrentCue?.Name);
    }

    [Fact]
    public void Model_HasValueEquality()
    {
        var item = MakeItem();
        Assert.Equal(Make(35, item, duration: 120), Make(35, item, duration: 120));
        Assert.NotEqual(Make(35, item, duration: 120), Make(36, item, duration: 120));
    }

    // MARK: - Cue markers (#773)

    private IReadOnlyList<MiniPlayerCueMarker> Markers(
        IEnumerable<Cue> cues,
        double duration = 120,
        List<CuePointType>? types = null,
        EditorMode editorMode = EditorMode.Cue,
        Guid? showGoTypeId = null) =>
        Make(0, Item(cues, duration), editorMode, duration, showGoTypeId, types).CueMarkers;

    [Fact]
    public void Markers_FractionsAndColorsInTimeOrder()
    {
        Assert.Equal(
            [
                new MiniPlayerCueMarker(10.0 / 120, "#FFA94D"),
                new MiniPlayerCueMarker(30.0 / 120, "#4ECDC4"),
                new MiniPlayerCueMarker(60.0 / 120, "#FFA94D")
            ],
            Markers([Cue(30, _tealId, name: "Verse 1"), Cue(10, _amberId, name: "Lights Up"), Cue(60, _amberId)]));
    }

    [Fact]
    public void Markers_ExcludeInvisibleTypes()
    {
        List<CuePointType> hidden = [Type(_amberId, "Amber", "#FFA94D", isVisible: false), Type(_tealId, "Teal", "#4ECDC4")];
        Assert.Equal(
            [new MiniPlayerCueMarker(30.0 / 120, "#4ECDC4")],
            Markers([Cue(10, _amberId), Cue(30, _tealId)], types: hidden));
    }

    [Fact]
    public void Markers_ExcludeUnresolvedTypes()
    {
        Assert.Equal(
            [new MiniPlayerCueMarker(30.0 / 120, "#4ECDC4")],
            Markers([Cue(10, Guid.NewGuid()), Cue(30, _tealId)]));
    }

    [Fact]
    public void Markers_SkipOutOfRangeTimesAndKeepBounds()
    {
        Assert.Equal(
            [new MiniPlayerCueMarker(0, "#FFA94D"), new MiniPlayerCueMarker(1, "#4ECDC4")],
            Markers([Cue(-5, _amberId), Cue(0, _amberId), Cue(120, _tealId), Cue(130, _tealId)]));
    }

    [Fact]
    public void Markers_EmptyWhenDurationUnknown()
    {
        Assert.Empty(Markers([Cue(10, _amberId)], duration: 0));
    }

    [Fact]
    public void Markers_EmptyWhenNoMedia()
    {
        Assert.Empty(Make(0, null, duration: 120).CueMarkers);
    }

    [Fact]
    public void Markers_IgnoreShowGoTypeFilter()
    {
        List<Cue> cues = [Cue(10, _amberId), Cue(30, _tealId)];
        Assert.Equal(Markers(cues), Markers(cues, editorMode: EditorMode.Show, showGoTypeId: _amberId));
    }

    [Fact]
    public void Markers_KeepDuplicatesAtTheSameTime()
    {
        Assert.Equal(2, Markers([Cue(30, _amberId), Cue(30, _tealId)]).Count);
    }
}
