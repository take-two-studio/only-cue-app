namespace OnlyCue.Core.AppModel.Workspace;

/// <summary>
/// The drag rule of the divider between the centre pane and the inspector.
/// Mirrors Swift <c>InspectorDivider</c>
/// (<c>OnlyCue/UI/Workspace/InspectorDivider.swift</c>).
/// </summary>
public static class InspectorDivider
{
    /// <summary>The widened hit area around the 1-point line (DS space md).</summary>
    public const double HitAreaWidth = 12;

    /// <summary>1, not 0: a zero minimum would swallow plain clicks in the hit
    /// area, which overlaps the waveform's click-to-seek target.</summary>
    public const double MinimumDragDistance = 1;

    /// <summary>
    /// The inspector width for a drag. <paramref name="translationX"/> is
    /// cumulative from the drag's start, so it applies to the width captured
    /// then — adding it to the live width would compound. Dragging left
    /// (negative) widens the right-hand inspector.
    /// </summary>
    public static double Width(double dragStartWidth, double translationX) =>
        Math.Min(
            Math.Max(dragStartWidth - translationX, CueListInspectorMetrics.MinWidth),
            CueListInspectorMetrics.MaxWidth);
}
