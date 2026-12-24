using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Swift's model is value types, so an undo snapshot is a plain copy. The C#
/// model is reference types; these pin that <c>DeepClone</c> shares nothing
/// mutable with its source, which is what an undo snapshot needs.
/// </summary>
public sealed class ModelCloneTests
{
    private static ProjectModel MakeModel()
    {
        var typeId = Guid.NewGuid();
        return new ProjectModel
        {
            Id = Guid.NewGuid(),
            Name = "Show",
            CuePointTypes = [new CuePointType { Id = typeId, Name = "General", ColorHex = "#4ECDC4", Hotkey = 1 }],
            Items =
            [
                new MediaItem
                {
                    Id = Guid.NewGuid(),
                    Media = new MediaReference { DisplayName = "a.wav", BookmarkData = [1, 2, 3], BundlePath = "Media/a.wav" },
                    Cues =
                    [
                        new Cue
                        {
                            Id = Guid.NewGuid(), TypeId = typeId, CueNumber = 1, Name = "One", Time = 2,
                            FadeTime = new FadeTime { FadeIn = 1, FadeOut = 2 }, Bpm = 120, BeatsPerBar = 4
                        }
                    ],
                    Lyrics = new Lyrics { OffsetSeconds = 0.5, Lines = [new LyricLine { Id = Guid.NewGuid(), Time = 1, Text = "la" }] },
                    Ma2PushTarget = new Ma2PushTarget { SequenceSlot = 1, TimecodeSlot = 2, IncludedTypeIds = [typeId] },
                    RememberedLtc = new StripedTimecodeTrack { LtcChannel = 1, ValidFrom = 0, ValidUntil = 10 },
                    LtcChannelSelection = LtcChannelSelection.Channel(1),
                    ColorHex = "#FF6B6B",
                    AlternateName = "Alt",
                    StartTimecodeFrames = 30
                }
            ],
            TimecodeSettings = new ProjectTimecodeSettings { Framerate = SmpteFramerate.Fps25 },
            PlaybackMode = PlaybackMode.Loop
        };
    }

    [Fact]
    public void ProjectClone_EncodesIdentically()
    {
        var model = MakeModel();
        model.ActiveItemId = model.Items[0].Id;

        var clone = model.DeepClone();

        Assert.Equal(ProjectModelCodec.Encode(model), ProjectModelCodec.Encode(clone));
    }

    [Fact]
    public void ProjectClone_SharesNoMutableState()
    {
        var model = MakeModel();
        var before = ProjectModelCodec.Encode(model);
        var clone = model.DeepClone();

        clone.Items[0].Cues[0].Name = "Changed";
        clone.Items[0].Cues[0].FadeTime.FadeIn = 9;
        clone.Items[0].Media.BookmarkData[0] = 99;
        clone.Items[0].Lyrics.Lines[0].Text = "changed";
        clone.Items[0].Ma2PushTarget!.IncludedTypeIds.Clear();
        clone.Items[0].RememberedLtc!.LtcChannel = 7;
        clone.CuePointTypes[0].Name = "Changed";
        clone.TimecodeSettings.Framerate = SmpteFramerate.Fps24;
        clone.Items.Clear();

        Assert.Equal(before, ProjectModelCodec.Encode(model));
        Assert.Equal("One", model.Items[0].Cues[0].Name);
        Assert.Equal(1, model.Items[0].Cues[0].FadeTime.FadeIn);
        Assert.Equal(1, model.Items[0].Media.BookmarkData[0]);
        Assert.Equal("la", model.Items[0].Lyrics.Lines[0].Text);
        Assert.Single(model.Items[0].Ma2PushTarget!.IncludedTypeIds);
        Assert.Equal(1, model.Items[0].RememberedLtc!.LtcChannel);
        Assert.Equal("General", model.CuePointTypes[0].Name);
        Assert.Equal(SmpteFramerate.Fps25, model.TimecodeSettings.Framerate);
    }

    [Fact]
    public void CueListClone_IsIndependent()
    {
        var cues = MakeModel().Items[0].Cues;

        var clone = cues.DeepClone();
        clone[0].Time = 99;

        Assert.Equal(2, cues[0].Time);
        Assert.Equal(cues[0].Id, clone[0].Id);
    }
}
