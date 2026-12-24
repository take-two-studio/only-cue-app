using OnlyCue.Core;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using static OnlyCue.Core.Tests.PresentationLogic.Fixtures;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>CueListColumnWidthsTests</c>, <c>ColumnResizeHandleTests</c>,
/// <c>ItemRowFillTests</c>, <c>InlineEditGateTests</c>,
/// <c>ActiveMediaNameHeaderTests</c>, <c>PlayheadClockHeaderTests</c>,
/// <c>MediaPreviewPlanTests</c>, <c>ShortcutReferencePopoverTests</c> and
/// <c>TableSelectionHighlightStylerTests</c> (the logic halves), plus the text
/// rules of the notes overlay, Show-mode footer and GO-type picker.
/// </summary>
public sealed class PanelPresentationTests
{
    // MARK: - CueListColumnWidths

    [Fact]
    public void ClampNumber_BelowMin_ReturnsLowerBound() =>
        Assert.Equal(CueListColumnWidths.NumberRange.Min, CueListColumnWidths.ClampNumber(0));

    [Fact]
    public void ClampNumber_AboveMax_ReturnsUpperBound() =>
        Assert.Equal(CueListColumnWidths.NumberRange.Max, CueListColumnWidths.ClampNumber(9999));

    [Fact]
    public void ClampNumber_InRange_ReturnsValue() => Assert.Equal(80, CueListColumnWidths.ClampNumber(80));

    [Fact]
    public void Defaults_AreInsideRanges()
    {
        Assert.True(CueListColumnWidths.NumberRange.Contains(CueListColumnWidths.NumberDefault));
        Assert.True(CueListColumnWidths.InfoRange.Contains(CueListColumnWidths.InfoDefault));
        Assert.True(CueListColumnWidths.FadeRange.Contains(CueListColumnWidths.FadeDefault));
    }

    [Fact]
    public void StorageKeys_AreTheMacOSKeys_AndDistinct()
    {
        Assert.Equal("cueList.numberColumnWidth", CueListColumnWidths.NumberStorageKey);
        Assert.Equal("cueList.fadeColumnWidth", CueListColumnWidths.FadeStorageKey);
        Assert.Equal("cueList.infoColumnWidth", CueListColumnWidths.InfoStorageKey);
        Assert.Equal(3, new[] { CueListColumnWidths.NumberStorageKey, CueListColumnWidths.FadeStorageKey, CueListColumnWidths.InfoStorageKey }.Distinct().Count());
    }

    [Fact]
    public void ClampInfo_Bounds()
    {
        Assert.Equal(CueListColumnWidths.InfoRange.Min, CueListColumnWidths.ClampInfo(0));
        Assert.Equal(CueListColumnWidths.InfoRange.Max, CueListColumnWidths.ClampInfo(9_999));
        var mid = (CueListColumnWidths.InfoRange.Min + CueListColumnWidths.InfoRange.Max) / 2;
        Assert.Equal(mid, CueListColumnWidths.ClampInfo(mid));
    }

    [Fact]
    public void ClampFade_Bounds()
    {
        Assert.Equal(CueListColumnWidths.FadeRange.Min, CueListColumnWidths.ClampFade(0));
        Assert.Equal(CueListColumnWidths.FadeRange.Max, CueListColumnWidths.ClampFade(9_999));
        var mid = (CueListColumnWidths.FadeRange.Min + CueListColumnWidths.FadeRange.Max) / 2;
        Assert.Equal(mid, CueListColumnWidths.ClampFade(mid));
    }

    // MARK: - ColumnResizeHandle

    private static readonly WidthRange HandleRange = new(64, 180);

    [Fact]
    public void Apply_ClampsBelowMin() => Assert.Equal(64, ColumnResizeHandle.Apply(-500, 100, HandleRange));

    [Fact]
    public void Apply_ClampsAboveMax() => Assert.Equal(180, ColumnResizeHandle.Apply(500, 100, HandleRange));

    [Fact]
    public void Apply_AddsDeltaWithinRange() => Assert.Equal(120, ColumnResizeHandle.Apply(20, 100, HandleRange));

    [Fact]
    public void Apply_NegativeDeltaWithinRange() => Assert.Equal(90, ColumnResizeHandle.Apply(-10, 100, HandleRange));

    [Fact]
    public void WriteIfChanged_SkipsWhenValueEqual()
    {
        var writes = 0;
        Assert.False(ColumnResizeHandle.WriteIfChanged(() => 100, _ => writes++, 100));
        Assert.Equal(0, writes);
    }

    [Fact]
    public void WriteIfChanged_WritesWhenValueDiffers()
    {
        double stored = 100;
        var writes = 0;
        Assert.True(ColumnResizeHandle.WriteIfChanged(() => stored, value => { stored = value; writes++; }, 120));
        Assert.Equal(1, writes);
        Assert.Equal(120, stored);
    }

    // MARK: - ItemRowFill

    [Fact]
    public void ActiveRow_UsesSelectionFill() => Assert.Equal("selection", ItemRowFill.Fill(true, "selection", "clear"));

    [Fact]
    public void InactiveRow_IsClear() => Assert.Equal("clear", ItemRowFill.Fill(false, "selection", "clear"));

    // MARK: - InlineEditGate

    [Fact]
    public void IsEditing_TreatsNullAndFalseAsNotEditing()
    {
        Assert.False(InlineEditGate.IsEditing(null));
        Assert.False(InlineEditGate.IsEditing(false));
    }

    [Fact]
    public void IsEditing_TrueWhenFieldFocused() => Assert.True(InlineEditGate.IsEditing(true));

    [Fact]
    public void StepShortcutsEnabled_OnlyWithActiveItemAndNotEditing() =>
        Assert.True(InlineEditGate.StepShortcutsEnabled(hasActiveItem: true, isEditingCueField: false));

    [Fact]
    public void StepShortcutsDisabled_WhileEditing() =>
        Assert.False(InlineEditGate.StepShortcutsEnabled(hasActiveItem: true, isEditingCueField: true));

    [Fact]
    public void StepShortcutsDisabled_WithoutActiveItem()
    {
        Assert.False(InlineEditGate.StepShortcutsEnabled(hasActiveItem: false, isEditingCueField: false));
        Assert.False(InlineEditGate.StepShortcutsEnabled(hasActiveItem: false, isEditingCueField: true));
    }

    // MARK: - ActiveMediaNameHeader

    [Fact]
    public void PresentName_IsShownVerbatim() => Assert.Equal("abc.mp3", ActiveMediaNameHeader.DisplayText("abc.mp3"));

    [Fact]
    public void NullName_FallsBackToPlaceholder() =>
        Assert.Equal(ActiveMediaNameHeader.Placeholder, ActiveMediaNameHeader.DisplayText(null));

    [Fact]
    public void EmptyName_FallsBackToPlaceholder() =>
        Assert.Equal(ActiveMediaNameHeader.Placeholder, ActiveMediaNameHeader.DisplayText(""));

    [Fact]
    public void IsPlaceholder_ReflectsPresence()
    {
        Assert.True(ActiveMediaNameHeader.IsPlaceholder(null));
        Assert.True(ActiveMediaNameHeader.IsPlaceholder(""));
        Assert.False(ActiveMediaNameHeader.IsPlaceholder("abc.mp3"));
        Assert.Equal("No media", ActiveMediaNameHeader.Placeholder);
    }

    // MARK: - PlayheadClockHeader

    [Fact]
    public void Clock_FormatsCurrentTimeAsSmpte() =>
        Assert.Equal("00:01:23:14", PlayheadClockHeader.ReadoutText(83.45, SmpteFramerate.Fps30));

    [Fact]
    public void Clock_FormatsZeroAsSmpte() =>
        Assert.Equal("00:00:00:00", PlayheadClockHeader.ReadoutText(0, SmpteFramerate.Fps30));

    [Fact]
    public void Clock_NegativeClampsToZero() =>
        Assert.Equal("00:00:00:00", PlayheadClockHeader.ReadoutText(-3, SmpteFramerate.Fps30));

    [Fact]
    public void Clock_CaptionIsTheShortFramerateName()
    {
        Assert.Equal("30 fps", PlayheadClockHeader.CaptionText(SmpteFramerate.Fps30));
        Assert.Equal("30 fps DF", PlayheadClockHeader.CaptionText(SmpteFramerate.Fps30Drop));
        Assert.Equal("25 fps", PlayheadClockHeader.CaptionText(SmpteFramerate.Fps25));
    }

    // MARK: - MediaPreviewPlan

    [Fact]
    public void Audio_ResolvedPath_IsWaveform() =>
        Assert.Equal(new MediaPreviewPlan.Waveform(@"C:\a.wav"), MediaPreviewPlan.Make(MediaKind.Audio, @"C:\a.wav"));

    [Fact]
    public void Video_ResolvedPath_IsPoster() =>
        Assert.Equal(new MediaPreviewPlan.Poster(@"C:\a.mov"), MediaPreviewPlan.Make(MediaKind.Video, @"C:\a.mov"));

    [Fact]
    public void UnresolvedMedia_IsUnavailable()
    {
        Assert.Equal(MediaPreviewPlan.Unavailable, MediaPreviewPlan.Make(MediaKind.Audio, null));
        Assert.Equal(MediaPreviewPlan.Unavailable, MediaPreviewPlan.Make(MediaKind.Video, ""));
    }

    // MARK: - ShortcutReference (ShortcutReferencePopover's rows)

    [Fact]
    public void ShortcutReference_ListsTheFiveRows_WithWindowsChords()
    {
        var rows = ShortcutReference.Rows(Keymap.Default);
        Assert.Equal(
            [
                new ShortcutReferenceRow("Import media", "Ctrl+O"),
                new ShortcutReferenceRow("Add cue at playhead", "M"),
                new ShortcutReferenceRow("Step to previous / next cue", "Up  Down"),
                new ShortcutReferenceRow("Toggle notes overlay", "Ctrl+Shift+N"),
                new ShortcutReferenceRow("Pause at each cue", "Ctrl+Shift+P")
            ],
            rows);
        Assert.Equal("Keyboard Shortcuts", ShortcutReference.Title);
    }

    [Fact]
    public void ShortcutReference_FollowsTheLiveKeymap()
    {
        var keymap = Keymap.Default;
        keymap.Rebind(KeymapAction.AddCue, new KeyChord("k", KeyModifiers.Shift));
        Assert.Equal("Shift+K", ShortcutReference.Rows(keymap)[1].Chord);
    }

    [Fact]
    public void ShortcutReference_CanUseTheMacSpelling()
    {
        Assert.Equal("⌘O", ShortcutReference.Rows(Keymap.Default, windowsSpelling: false)[0].Chord);
    }

    // MARK: - TableSelectionHighlightStyler (the enclosing-table walk)

    private sealed class Node(string kind, Node? parent = null)
    {
        public string Kind { get; } = kind;

        public Node? Parent { get; } = parent;
    }

    [Fact]
    public void EnclosingTable_FindsTheTableAboveTheProbe()
    {
        var table = new Node("table");
        var row = new Node("row", table);
        var probe = new Node("probe", row);

        Assert.Same(table, TableSelectionHighlightStyler.EnclosingTable(probe, node => node.Parent, node => node.Kind == "table"));
    }

    [Fact]
    public void EnclosingTable_ReturnsNull_WhenNoEnclosingTable()
    {
        var probe = new Node("probe", new Node("container"));
        Assert.Null(TableSelectionHighlightStyler.EnclosingTable(probe, node => node.Parent, node => node.Kind == "table"));
    }

    [Fact]
    public void EnclosingTable_PicksTheNearestTable()
    {
        var outer = new Node("table");
        var inner = new Node("table", new Node("pane", outer));
        var probe = new Node("probe", new Node("row", inner));

        Assert.Same(inner, TableSelectionHighlightStyler.EnclosingTable(probe, node => node.Parent, node => node.Kind == "table"));
    }

    // MARK: - Notes overlay / Show-mode footer / GO-type picker text

    [Fact]
    public void NotesOverlay_HiddenWithoutACueOrNotes()
    {
        Assert.Null(NotesOverlayText.DisplayText(null, showCueIdPrefix: false, cueNumberLabel: null));
        Assert.Null(NotesOverlayText.DisplayText(Cue(1, notes: ""), showCueIdPrefix: true, cueNumberLabel: "3"));
    }

    [Fact]
    public void NotesOverlay_ShowsTheNotes_WithTheOptionalCueIdPrefix()
    {
        var cue = Cue(1, notes: "Spot on Anna");
        Assert.Equal("Spot on Anna", NotesOverlayText.DisplayText(cue, showCueIdPrefix: false, cueNumberLabel: "3"));
        Assert.Equal("[3] Spot on Anna", NotesOverlayText.DisplayText(cue, showCueIdPrefix: true, cueNumberLabel: "3"));
        Assert.Equal("Spot on Anna", NotesOverlayText.DisplayText(cue, showCueIdPrefix: true, cueNumberLabel: null));
        Assert.Equal(42, NotesOverlayText.FontSize(1.5));
    }

    [Fact]
    public void ShowModeFooter_Text() => Assert.Equal("Read-only — Show Mode", ShowModeFooter.Text);

    [Fact]
    public void ShowGoTypePicker_OffersAllThenEachType_TaggedAsMacOSStoresThem()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var options = ShowGoTypePicker.Options([Type(id, "Lighting", "#FFD93D")]);

        Assert.Equal(
            [
                new ShowGoTypeOption("", "All", null),
                new ShowGoTypeOption("0F8FAD5B-D9CB-469F-A165-70867728950E", "Lighting", "#FFD93D")
            ],
            options);
        // The tag round-trips through the existing GO filter.
        Assert.Equal(id, CueListGoFilter.Resolve(options[1].Tag, [Type(id, "Lighting", "#FFD93D")], isShowMode: true));
    }
}
