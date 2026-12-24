using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>A timecode-output pill beside the playhead clock (macOS
/// <c>LTCStatusPill</c> / <c>MTCStatusPill</c>, v0.31–v0.32).</summary>
public sealed record TimecodePill(bool IsVisible, TimecodeOutputState State, string Text, string Detail)
{
    public static TimecodePill Hidden(string text) => new(false, TimecodeOutputState.Off, text, string.Empty);
}

/// <summary>What the app reports about LTC and MTC output each tick.</summary>
public sealed record OutputStatusInput(
    bool LtcEnabled, bool LtcComplete, bool LtcRunning, string? LtcError,
    bool MtcEnabled, bool MtcComplete, bool MtcRunning, string? MtcError);

/// <summary>The HUD over the preview: the active cue's notes or the current
/// lyric line, styled by the Notes Overlay Appearance preferences.</summary>
public sealed partial class OverlayViewModel : ObservableObject
{
    [ObservableProperty]
    private string? _text;

    [ObservableProperty]
    private NotesOverlayPosition _position = NotesOverlayPosition.Bottom;

    [ObservableProperty]
    private double _fontSize = NotesOverlayText.BaseFontSize;

    [ObservableProperty]
    private string _textColorHex = "#FFFFFF";

    [ObservableProperty]
    private string? _backgroundColorHex;
}

public sealed partial class DocumentViewModel
{
    private NotesOverlayPreferences _overlayPreferences = NotesOverlayPreferences.Default;

    [ObservableProperty]
    private TimecodePill _ltcPill = TimecodePill.Hidden(LtcStatusLabel.PillText);

    [ObservableProperty]
    private TimecodePill _mtcPill = TimecodePill.Hidden(MtcStatusLabel.PillText);

    public OverlayViewModel Overlay { get; } = new();

    /// <summary>Updates both pills from the outputs' state, using the same
    /// state machine and copy as macOS.</summary>
    public void UpdateOutputStatus(OutputStatusInput input)
    {
        var timecode = Transport.CurrentTimecode;
        var ltcState = LtcStatusLabel.State(input.LtcComplete, input.LtcRunning, input.LtcError);
        LtcPill = new TimecodePill(
            LtcStatusLabel.IsPillVisible(input.LtcEnabled), ltcState, LtcStatusLabel.PillText,
            L.T(LtcStatusLabel.StatusText(ltcState, timecode, input.LtcError)));
        var mtcState = MtcStatusLabel.State(input.MtcComplete, input.MtcRunning, input.MtcError);
        MtcPill = new TimecodePill(
            MtcStatusLabel.IsPillVisible(input.MtcEnabled), mtcState, MtcStatusLabel.PillText,
            L.T(MtcStatusLabel.StatusText(mtcState, timecode, input.MtcError)));
    }

    /// <summary>Re-reads the overlay appearance (after the preferences sheet).</summary>
    public void ReloadOverlayPreferences()
    {
        _overlayPreferences = new NotesOverlayPreferencesStore(Services.Settings).Load();
        Overlay.Position = _overlayPreferences.Position;
        Overlay.FontSize = NotesOverlayText.FontSize(_overlayPreferences.FontScale);
        Overlay.TextColorHex = _overlayPreferences.TextColorHex;
        Overlay.BackgroundColorHex = _overlayPreferences.BackgroundColorHex;
        UpdateOverlay(Engine.CurrentTime);
    }

    private void UpdateOverlay(double time)
    {
        string? text = null;
        if (ActiveItem is { } item)
        {
            if (ShowNotesOverlay)
            {
                var cue = item.ActiveCue(time, ShowGoTypeId);
                text = NotesOverlayText.DisplayText(
                    cue, _overlayPreferences.ShowCueIdPrefix,
                    cue?.CueNumber is { } number ? FadeTimeFormatting.FormatNumber(number) : null);
            }

            if (text is null && ShowLyricsOverlay && LyricsHudContent.From(item.Lyrics, time) is { } hud)
            {
                text = hud.NextText is { Length: > 0 } next ? hud.CurrentText + "\n" + next : hud.CurrentText;
            }
        }

        Overlay.Text = text;
    }

    partial void OnShowNotesOverlayChanged(bool value) => UpdateOverlay(Engine.CurrentTime);

    partial void OnShowLyricsOverlayChanged(bool value) => UpdateOverlay(Engine.CurrentTime);
}
