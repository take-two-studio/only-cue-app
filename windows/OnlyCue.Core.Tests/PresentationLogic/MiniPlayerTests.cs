using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>MiniKeyChordTests</c>, <c>MiniPlaybackActionsTests</c>,
/// <c>MiniPlaybackGateTests</c>, <c>MiniPlaybackKeymapTests</c>,
/// <c>MiniPlayerCollapseTests</c> and <c>MiniPlayerSizeTests</c>. The
/// <c>NSEvent</c> characters of <c>MiniKeyChord</c> become WinUI virtual-key
/// codes.
/// </summary>
public sealed class MiniPlayerTests
{
    // MARK: - MiniKeyChord

    [Fact]
    public void MiniKeyChord_Space()
    {
        Assert.Equal(new KeyChord("space"), MiniKeyChord.From(0x20, KeyModifiers.None));
    }

    [Fact]
    public void MiniKeyChord_LeftArrow()
    {
        Assert.Equal(new KeyChord("leftArrow"), MiniKeyChord.From(0x25, KeyModifiers.None));
    }

    [Fact]
    public void MiniKeyChord_Return()
    {
        Assert.Equal(new KeyChord("return"), MiniKeyChord.From(0x0D, KeyModifiers.None));
    }

    [Fact]
    public void MiniKeyChord_BracketWithNoModifiers()
    {
        Assert.Equal(new KeyChord("]"), MiniKeyChord.From(0xDD, KeyModifiers.None));
    }

    [Fact]
    public void MiniKeyChord_LetterLowercasedAndModifierCaptured()
    {
        Assert.Equal(new KeyChord("p", KeyModifiers.Command), MiniKeyChord.FromWindowsKey(0x50, virtualKeyModifiers: 1));
    }

    [Fact]
    public void MiniKeyChord_UnmappedKeyYieldsNull()
    {
        // NSEvent's nil characters → a key with no binding (F13).
        Assert.Null(MiniKeyChord.From(0x7C, KeyModifiers.None));
    }

    // MARK: - MiniPlaybackActions

    [Fact]
    public void RateChangeMapping()
    {
        Assert.Equal(PlaybackRateChange.Up, MiniPlaybackActions.RateChange(MiniPlaybackAction.RateUp));
        Assert.Equal(PlaybackRateChange.Down, MiniPlaybackActions.RateChange(MiniPlaybackAction.RateDown));
        Assert.Equal(PlaybackRateChange.Reset, MiniPlaybackActions.RateChange(MiniPlaybackAction.RateReset));
        Assert.Null(MiniPlaybackActions.RateChange(MiniPlaybackAction.PlayPause));
    }

    [Fact]
    public void SeekTarget_MapsFractionToSeconds()
    {
        Assert.Equal(100, MiniPlaybackActions.SeekTarget(0.5, 200));
    }

    [Fact]
    public void SeekTarget_ClampsOutOfRangeFractions()
    {
        Assert.Equal(0, MiniPlaybackActions.SeekTarget(-0.2, 200));
        Assert.Equal(200, MiniPlaybackActions.SeekTarget(1.5, 200));
    }

    [Fact]
    public void SeekTarget_NullForNonPositiveDuration()
    {
        Assert.Null(MiniPlaybackActions.SeekTarget(0.5, 0));
        Assert.Null(MiniPlaybackActions.SeekTarget(0.5, -10));
    }

    [Fact]
    public void JumpTarget_NeverGoesBelowZero()
    {
        Assert.Equal(4, MiniPlaybackActions.JumpTarget(currentTime: 5, seconds: -1));
        Assert.Equal(0, MiniPlaybackActions.JumpTarget(currentTime: 0.4, seconds: -1));
    }

    // MARK: - MiniPlaybackGate

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    public void Gate_TruthTable(bool panelVisible, bool isFrontmostDocument, bool mainWindowIsKey, bool expected)
    {
        Assert.Equal(expected, MiniPlaybackGate.ShouldHandle(panelVisible, isFrontmostDocument, mainWindowIsKey));
        Assert.Equal(
            expected,
            MiniPlaybackGate.ShouldHandle(new MiniPlaybackGate.Inputs(panelVisible, isFrontmostDocument, mainWindowIsKey)));
    }

    // MARK: - MiniPlaybackKeymap

    [Fact]
    public void Keymap_DefaultSpaceMapsToPlayPause()
    {
        var chord = Keymap.Default.ChordFor(KeymapAction.PlayPause);
        Assert.Equal(MiniPlaybackAction.PlayPause, MiniPlaybackKeymap.Action(chord, Keymap.Default));
    }

    [Fact]
    public void Keymap_DefaultArrowsMapToJumpAndStep()
    {
        Assert.Equal(MiniPlaybackAction.JumpBack,
            MiniPlaybackKeymap.Action(Keymap.Default.ChordFor(KeymapAction.JumpBack), Keymap.Default));
        Assert.Equal(MiniPlaybackAction.StepNextCue,
            MiniPlaybackKeymap.Action(Keymap.Default.ChordFor(KeymapAction.StepNextCue), Keymap.Default));
    }

    [Fact]
    public void Keymap_RateKeysMap()
    {
        Assert.Equal(MiniPlaybackAction.RateUp,
            MiniPlaybackKeymap.Action(Keymap.Default.ChordFor(KeymapAction.PlaybackRateUp), Keymap.Default));
    }

    [Fact]
    public void Keymap_GoMaps()
    {
        Assert.Equal(MiniPlaybackAction.Go,
            MiniPlaybackKeymap.Action(Keymap.Default.ChordFor(KeymapAction.Go), Keymap.Default));
    }

    [Fact]
    public void Keymap_ExcludedActionsAreIgnored()
    {
        Assert.Null(MiniPlaybackKeymap.Action(Keymap.Default.ChordFor(KeymapAction.AddCue), Keymap.Default));
    }

    [Fact]
    public void Keymap_UnknownChordIsIgnored()
    {
        Assert.Null(MiniPlaybackKeymap.Action(new KeyChord("q"), Keymap.Default));
    }

    [Fact]
    public void Keymap_CustomRebindResolves()
    {
        var keymap = Keymap.Default;
        keymap.Rebind(KeymapAction.PlayPause, new KeyChord("p"));
        Assert.Equal(MiniPlaybackAction.PlayPause, MiniPlaybackKeymap.Action(new KeyChord("p"), keymap));
    }

    // MARK: - MiniPlayerCollapse

    [Fact]
    public void Close_CollapsesWhenMiniVisible()
    {
        Assert.Equal(MiniPlayerCloseOutcome.CollapseToMini, MiniPlayerCollapse.OnMainWindowClose(miniVisible: true));
    }

    [Fact]
    public void Close_ClosesDocumentWhenMiniHidden()
    {
        Assert.Equal(MiniPlayerCloseOutcome.CloseDocument, MiniPlayerCollapse.OnMainWindowClose(miniVisible: false));
    }

    [Fact]
    public void MiniClose_RestoresMainWhenHidden()
    {
        Assert.Equal(MiniPlayerMiniCloseOutcome.RestoreMainWindow, MiniPlayerCollapse.OnMiniClose(mainWindowHidden: true));
    }

    [Fact]
    public void MiniClose_JustClosesWhenMainVisible()
    {
        Assert.Equal(MiniPlayerMiniCloseOutcome.JustCloseMini, MiniPlayerCollapse.OnMiniClose(mainWindowHidden: false));
    }

    // MARK: - MiniPlayerSize

    [Fact]
    public void Size_Constants()
    {
        Assert.Equal(660, MiniPlayerSize.Min);
        Assert.Equal(1000, MiniPlayerSize.Max);
        Assert.Equal(660, MiniPlayerSize.Default);
    }

    [Fact]
    public void Size_ClampBelowMin_ReturnsMin()
    {
        Assert.Equal(660, MiniPlayerSize.Clamp(620));
        Assert.Equal(660, MiniPlayerSize.Clamp(0));
        Assert.Equal(660, MiniPlayerSize.Clamp(-100));
    }

    [Fact]
    public void Size_ClampAboveMax_ReturnsMax()
    {
        Assert.Equal(1000, MiniPlayerSize.Clamp(1200));
        Assert.Equal(1000, MiniPlayerSize.Clamp(5000));
    }

    [Fact]
    public void Size_ClampInRange_Unchanged()
    {
        Assert.Equal(660, MiniPlayerSize.Clamp(660));
        Assert.Equal(800, MiniPlayerSize.Clamp(800));
        Assert.Equal(1000, MiniPlayerSize.Clamp(1000));
    }

    [Fact]
    public void Size_ClampNonFinite_ReturnsDefault()
    {
        Assert.Equal(MiniPlayerSize.Default, MiniPlayerSize.Clamp(double.NaN));
        Assert.Equal(MiniPlayerSize.Default, MiniPlayerSize.Clamp(double.PositiveInfinity));
    }

    // MARK: - MiniPlayerContext

    [Fact]
    public void Context_DefaultsToCueModeAllTypes_AndNotifiesOnChange()
    {
        var context = new MiniPlayerContext();
        Assert.Equal(EditorMode.Cue, context.EditorMode);
        Assert.Null(context.ShowGoTypeId);

        var raised = 0;
        context.Changed += (_, _) => raised++;
        context.EditorMode = EditorMode.Show;
        context.EditorMode = EditorMode.Show;
        context.ShowGoTypeId = Guid.NewGuid();

        Assert.Equal(2, raised);
    }
}
