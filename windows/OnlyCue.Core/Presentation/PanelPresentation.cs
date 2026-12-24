using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>An inclusive width range — Swift's <c>ClosedRange&lt;CGFloat&gt;</c>.</summary>
public readonly record struct WidthRange(double Min, double Max)
{
    public bool Contains(double value) => value >= Min && value <= Max;

    public double Clamp(double value) => Math.Min(Math.Max(value, Min), Max);
}

/// <summary>
/// Shared widths for the cue list's Number, Fade and Info columns, persisted
/// app-wide; Name absorbs the rest and stays widest (#661). Mirrors Swift
/// <c>CueListColumnWidths</c> (<c>OnlyCue/UI/CueListColumnWidths.swift</c>).
/// </summary>
public static class CueListColumnWidths
{
    public static readonly WidthRange NumberRange = new(40, 120);

    /// <summary>The per-cue fade column, between Name and Info (#804).</summary>
    public static readonly WidthRange FadeRange = new(44, 96);

    public static readonly WidthRange InfoRange = new(72, 220);

    public const double NumberDefault = 44;
    public const double FadeDefault = 56;
    public const double InfoDefault = 110;

    public const string NumberStorageKey = "cueList.numberColumnWidth";
    public const string FadeStorageKey = "cueList.fadeColumnWidth";
    public const string InfoStorageKey = "cueList.infoColumnWidth";

    public static double ClampNumber(double width) => NumberRange.Clamp(width);

    public static double ClampFade(double width) => FadeRange.Clamp(width);

    public static double ClampInfo(double width) => InfoRange.Clamp(width);
}

/// <summary>
/// The drag math of a column's trailing-edge resize handle. Mirrors Swift
/// <c>ColumnResizeHandle</c> (<c>OnlyCue/UI/ColumnResizeHandle.swift</c>).
/// </summary>
public static class ColumnResizeHandle
{
    /// <summary>The invisible hit strip's width.</summary>
    public const double HandleWidth = 6;

    /// <summary>A plain press must not start a resize (#269).</summary>
    public const double MinimumDragDistance = 2;

    /// <summary>The width for a drag of <paramref name="delta"/> from the width
    /// captured at drag start, clamped.</summary>
    public static double Apply(double delta, double start, WidthRange range) => range.Clamp(start + delta);

    /// <summary>Writes only when the value changed — a redundant write to a
    /// persisted setting triggers layout invalidation mid-drag (#269). Returns
    /// whether it wrote.</summary>
    public static bool WriteIfChanged(Func<double> get, Action<double> set, double value)
    {
        if (get() == value)
        {
            return false;
        }

        set(value);
        return true;
    }
}

/// <summary>The media sidebar row's selection pill: the active row gets the
/// selection fill, every other row none (Figma 318:1238). Mirrors Swift
/// <c>ItemRowFill</c>, generic over the brush type.</summary>
public static class ItemRowFill
{
    public static T Fill<T>(bool isActive, T selection, T clear) => isActive ? selection : clear;
}

/// <summary>
/// While an inline cue field (name / number / fade) is being edited, the bare
/// arrow-key transport shortcuts yield so the caret can move (#573). Mirrors
/// Swift <c>InlineEditGate</c> (<c>OnlyCue/UI/InlineEditFocus.swift</c>).
/// </summary>
public static class InlineEditGate
{
    /// <summary>Absent and false both mean "not editing".</summary>
    public static bool IsEditing(bool? focusedValue) => focusedValue == true;

    public static bool StepShortcutsEnabled(bool hasActiveItem, bool isEditingCueField) =>
        hasActiveItem && !isEditingCueField;
}

/// <summary>The active clip's name above the playhead clock (#575). Mirrors
/// Swift <c>ActiveMediaNameHeader</c>.</summary>
public static class ActiveMediaNameHeader
{
    public const string Placeholder = "No media";

    public static string DisplayText(string? resolvedName) =>
        string.IsNullOrEmpty(resolvedName) ? Placeholder : resolvedName;

    /// <summary>Drives the quieter placeholder colour.</summary>
    public static bool IsPlaceholder(string? resolvedName) => string.IsNullOrEmpty(resolvedName);
}

/// <summary>
/// The playhead clock's readout and framerate caption. Mirrors Swift
/// <c>PlayheadClockHeader</c>, whose readout is
/// <c>TimeFormat.smpte(currentTime, rate:)</c>.
/// </summary>
public static class PlayheadClockHeader
{
    /// <summary>SMPTE <c>HH:MM:SS:FF</c> (<c>;</c> before the frames for
    /// drop-frame); negatives clamp to zero.</summary>
    public static string ReadoutText(double seconds, SmpteFramerate rate) =>
        Timecode.FromTotalSeconds(Math.Max(0, seconds), rate).DisplayString;

    /// <summary>The quiet <c>30 fps</c> caption at the clock's top right.</summary>
    public static string CaptionText(SmpteFramerate rate) => SmpteFramerateLabels.ShortDisplayName(rate);
}

/// <summary>
/// What the Edit Media preview strip shows. Mirrors Swift
/// <c>MediaPreviewPlan</c> (<c>OnlyCue/UI/MediaPreviewPlan.swift</c>), taking the
/// already-resolved file path: resolving a media reference on Windows is the
/// media package's job (spec W3).
/// </summary>
public abstract record MediaPreviewPlan
{
    private MediaPreviewPlan()
    {
    }

    public static MediaPreviewPlan Unavailable { get; } = new UnavailablePlan();

    /// <param name="resolvedPath"><c>null</c> or empty when the reference did
    /// not resolve (stale or missing file).</param>
    public static MediaPreviewPlan Make(MediaKind kind, string? resolvedPath)
    {
        if (string.IsNullOrEmpty(resolvedPath))
        {
            return Unavailable;
        }

        return kind == MediaKind.Audio ? new Waveform(resolvedPath) : new Poster(resolvedPath);
    }

    public sealed record Waveform(string Path) : MediaPreviewPlan;

    public sealed record Poster(string Path) : MediaPreviewPlan;

    public sealed record UnavailablePlan : MediaPreviewPlan;
}

/// <summary>One row of the keyboard-shortcut reference.</summary>
public sealed record ShortcutReferenceRow(string Label, string Chord);

/// <summary>
/// The rows of the empty state's shortcut reference. Mirrors Swift
/// <c>ShortcutReferencePopover</c>: it reads the live keymap, so hints stay
/// accurate after rebinding.
/// </summary>
public static class ShortcutReference
{
    public const string Title = "Keyboard Shortcuts";

    public static IReadOnlyList<ShortcutReferenceRow> Rows(Keymap keymap, bool windowsSpelling = true)
    {
        string Chord(KeymapAction action)
        {
            var chord = keymap.ChordFor(action);
            return windowsSpelling ? chord.WindowsDisplayString : chord.DisplayString;
        }

        return
        [
            new("Import media", Chord(KeymapAction.ImportMedia)),
            new("Add cue at playhead", Chord(KeymapAction.AddCue)),
            new("Step to previous / next cue", $"{Chord(KeymapAction.StepPrevCue)}  {Chord(KeymapAction.StepNextCue)}"),
            new("Toggle notes overlay", Chord(KeymapAction.ToggleNotesOverlay)),
            new("Pause at each cue", Chord(KeymapAction.TogglePauseAtEachCue))
        ];
    }
}

/// <summary>
/// The logic half of Swift <c>TableSelectionHighlightStyler</c>: walk <i>up</i>
/// from a per-row probe to the nearest enclosing table, so each row reaches its
/// own list and never another pane's. On WinUI the walk runs over
/// <c>VisualTreeHelper.GetParent</c> and the shell then turns off the list's
/// type-select (<c>IsTextSearchEnabled</c>) and system selection visual.
/// </summary>
public static class TableSelectionHighlightStyler
{
    public static TNode? EnclosingTable<TNode>(TNode start, Func<TNode, TNode?> parent, Func<TNode, bool> isTable)
        where TNode : class
    {
        for (var node = start; node is not null; node = parent(node))
        {
            if (isTable(node))
            {
                return node;
            }
        }

        return null;
    }
}

/// <summary>
/// The text of the notes HUD. Mirrors Swift <c>NotesOverlayView</c>: nothing
/// without an active cue or with empty notes (the toggle stays on, the layer
/// disappears), and an optional <c>[label]</c> prefix.
/// </summary>
public static class NotesOverlayText
{
    /// <summary>The point size at font scale 1×.</summary>
    public const double BaseFontSize = 28;

    public static string? DisplayText(Cue? activeCue, bool showCueIdPrefix, string? cueNumberLabel)
    {
        if (activeCue is null || activeCue.Notes.Length == 0)
        {
            return null;
        }

        return showCueIdPrefix && cueNumberLabel is not null ? $"[{cueNumberLabel}] {activeCue.Notes}" : activeCue.Notes;
    }

    public static double FontSize(double fontScale) => BaseFontSize * fontScale;
}

/// <summary>The Show-mode read-only footer (Figma 318:1608). Mirrors Swift
/// <c>ShowModeFooter</c>.</summary>
public static class ShowModeFooter
{
    public const string Text = "Read-only — Show Mode";
    public const string AccessibilityId = "showModeReadOnlyFooter";
}

/// <summary>One entry of the Show-mode GO-type picker: its stored tag, label
/// and swatch colour (<c>null</c> for All).</summary>
public sealed record ShowGoTypeOption(string Tag, string Label, string? ColorHex);

/// <summary>
/// The Show-mode "GO walks" picker (#657). Mirrors Swift <c>ShowGoTypePicker</c>:
/// "All" (tag <c>""</c>) then one entry per type, tagged with the type's id as
/// Swift's <c>uuidString</c> spells it (upper-case), which
/// <see cref="CueListGoFilter.Resolve"/> reads back.
/// </summary>
public static class ShowGoTypePicker
{
    public const string Caption = "GO walks";
    public const string AccessibilityLabel = "GO cue type";

    public static IReadOnlyList<ShowGoTypeOption> Options(IEnumerable<CuePointType> types) =>
        new[] { new ShowGoTypeOption(string.Empty, "All", null) }
            .Concat(types.Select(type => new ShowGoTypeOption(
                type.Id.ToString("D").ToUpperInvariant(), type.Name, type.ColorHex)))
            .ToList();
}
