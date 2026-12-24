using OnlyCue.Core.AppModel.Keyboard;

namespace OnlyCue.Core.Tests.AppModel.Keyboard;

/// <summary>Ports <c>OnlyCueTests/KeymapActionTests.swift</c> and
/// <c>OnlyCueTests/KeymapDocumentActionsTests.swift</c>.</summary>
public sealed class KeymapActionTests
{
    [Fact]
    public void GoAndStop_Exist_WithStableRawValues()
    {
        Assert.Equal(KeymapAction.Go, KeymapActions.Parse("go"));
        Assert.Equal(KeymapAction.Stop, KeymapActions.Parse("stop"));
    }

    [Fact]
    public void GoAndStop_HaveDisplayNames()
    {
        Assert.Equal("Go", KeymapAction.Go.DisplayName());
        Assert.Equal("Stop", KeymapAction.Stop.DisplayName());
    }

    [Fact]
    public void DefaultKeymap_IsTotalOverAllActions()
    {
        var map = Keymap.Default;
        foreach (var action in KeymapActions.All)
        {
            Assert.True(Keymap.DefaultBindings.ContainsKey(action), $"missing default for {action.RawValue()}");
            _ = map.ChordFor(action);
        }
    }

    [Fact]
    public void RawValues_AreTheMacOSIdentifiers()
    {
        // Spec W5: presets are portable, so the JSON keys are the Swift case names.
        Assert.Equal("importMedia", KeymapAction.ImportMedia.RawValue());
        Assert.Equal("addCueOfType0", KeymapAction.AddCueOfType0.RawValue());
        Assert.Equal("playbackRateReset", KeymapAction.PlaybackRateReset.RawValue());
        Assert.Null(KeymapActions.Parse("ImportMedia"));
        Assert.Null(KeymapActions.Parse(""));
    }

    [Fact]
    public void EveryAction_HasADisplayName()
    {
        Assert.All(KeymapActions.All, action => Assert.NotEqual(action.RawValue(), action.DisplayName()));
    }

    // MARK: - KeymapDocumentActionsTests

    [Fact]
    public void DocumentWindowDefaults_MatchTheLiteralsTheyReplace()
    {
        var expected = new Dictionary<KeymapAction, KeyChord>
        {
            [KeymapAction.AddCue] = new("m"),
            [KeymapAction.PlayPause] = new("space"),
            [KeymapAction.JumpBack] = new("leftArrow"),
            [KeymapAction.JumpForward] = new("rightArrow"),
            [KeymapAction.StepPrevCue] = new("upArrow"),
            [KeymapAction.StepNextCue] = new("downArrow"),
            [KeymapAction.AddCueOfType0] = new("0")
        };
        foreach (var (action, chord) in expected)
        {
            Assert.Equal(chord, Keymap.Default.ChordFor(action));
        }
    }

    [Fact]
    public void AddCueOfType_MapsDigitToSlot()
    {
        Assert.Equal(KeymapAction.AddCueOfType0, KeymapActions.AddCueOfType(0));
        Assert.Equal(KeymapAction.AddCueOfType3, KeymapActions.AddCueOfType(3));
        Assert.Equal(KeymapAction.AddCueOfType9, KeymapActions.AddCueOfType(9));
        Assert.Null(KeymapActions.AddCueOfType(10));
        Assert.Null(KeymapActions.AddCueOfType(-1));
    }

    [Fact]
    public void AllCueTypeSlots_HaveDigitDefaults()
    {
        for (var digit = 0; digit <= 9; digit++)
        {
            var action = KeymapActions.AddCueOfType(digit);
            Assert.NotNull(action);
            Assert.Equal(new KeyChord(digit.ToString(System.Globalization.CultureInfo.InvariantCulture)), Keymap.Default.ChordFor(action.Value));
        }
    }

    [Fact]
    public void EditorListsTheDocumentWindowActions()
    {
        var all = KeymapActions.All.ToHashSet();
        foreach (var action in new[]
                 {
                     KeymapAction.AddCue, KeymapAction.PlayPause, KeymapAction.JumpBack, KeymapAction.JumpForward,
                     KeymapAction.StepPrevCue, KeymapAction.StepNextCue, KeymapAction.AddCueOfType0
                 })
        {
            Assert.Contains(action, all);
        }
    }
}
