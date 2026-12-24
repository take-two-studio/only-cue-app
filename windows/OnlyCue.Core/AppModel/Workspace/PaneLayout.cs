using System.Text.Json.Serialization;

namespace OnlyCue.Core.AppModel.Workspace;

/// <summary>
/// The item-list sidebar's width contract. Mirrors Swift
/// <c>SidebarMetrics</c> (<c>OnlyCue/UI/Workspace/SidebarMetrics.swift</c>).
/// </summary>
public static class SidebarMetrics
{
    /// <summary>240 — the Figma 318:1311 sidebar width.</summary>
    public const double MinWidth = 240;

    public const double IdealWidth = 240;

    /// <summary>320 — beyond this the 1280 design width cannot seat a 560 centre
    /// pane plus a 340 inspector.</summary>
    public const double MaxWidth = 320;
}

/// <summary>
/// The cue-list inspector pane's width contract — the single source of truth
/// (issue #297). Mirrors Swift <c>CueListInspectorMetrics</c>
/// (<c>OnlyCue/UI/CueListInspectorMetrics.swift</c>).
/// </summary>
public static class CueListInspectorMetrics
{
    /// <summary>340: wide enough that the greedy centre pane cannot starve the
    /// clock and columns into clipping (#530).</summary>
    public const double MinWidth = 340;

    /// <summary>360 = Figma 318:1311 (sidebar 240 + centre 680 + 360 = 1280).</summary>
    public const double IdealWidth = 360;

    public const double MaxWidth = 400;
}

/// <summary>
/// The divider-position arithmetic of Swift <c>SidebarWidthBridge</c>
/// (<c>OnlyCue/UI/Workspace/SidebarWidthBridge.swift</c>): the reported sidebar
/// width and the split divider position differ by an inset that is derived from
/// the live pair rather than hard-coded.
/// </summary>
public static class SidebarWidthBridge
{
    public static double Inset(double measuredWidth, double dividerPosition) => dividerPosition - measuredWidth;

    /// <summary>The divider position that yields <paramref name="targetWidth"/>
    /// of visible sidebar; with no observed pair yet, the target unadjusted.</summary>
    public static double DividerPosition(double targetWidth, double? inset) => targetWidth + (inset ?? 0);
}

/// <summary>
/// One editor mode's pane arrangement. Mirrors Swift <c>PaneLayout</c>
/// (<c>OnlyCue/UI/Workspace/PaneLayout.swift</c>).
/// </summary>
/// <remarks>
/// Collapsed panes keep their width: collapsing is a visibility flag, never a
/// width of zero, so collapsing twice returns a pane to the width it had, and
/// clamping on a narrow window does not destroy the value chosen on a wide one.
/// </remarks>
public sealed record PaneLayout(
    [property: JsonPropertyName("sidebarWidth")] double SidebarWidth,
    [property: JsonPropertyName("isSidebarCollapsed")] bool IsSidebarCollapsed,
    [property: JsonPropertyName("inspectorWidth")] double InspectorWidth,
    [property: JsonPropertyName("isInspectorCollapsed")] bool IsInspectorCollapsed)
{
    /// <summary>The centre pane's floor; below this the waveform well and the
    /// transport bar start clipping.</summary>
    public const double CenterMinimumWidth = 560;

    public static PaneLayout Default { get; } =
        new(SidebarMetrics.IdealWidth, false, CueListInspectorMetrics.IdealWidth, false);

    /// <summary>The width the sidebar actually occupies right now.</summary>
    [JsonIgnore]
    public double EffectiveSidebarWidth => IsSidebarCollapsed ? 0 : SidebarWidth;

    /// <summary>The width the inspector actually occupies right now.</summary>
    [JsonIgnore]
    public double EffectiveInspectorWidth => IsInspectorCollapsed ? 0 : InspectorWidth;

    /// <summary>
    /// Fits this layout into <paramref name="available"/> points of window width,
    /// shedding in a fixed order: shrink the inspector to its minimum, collapse
    /// it, shrink the sidebar to its minimum, collapse it. Never widens a pane
    /// and never touches the stored preset — callers clamp a copy on apply.
    /// Mirrors Swift <c>PaneLayout.clamped(toAvailableWidth:)</c>.
    /// </summary>
    public PaneLayout Clamped(double available)
    {
        var result = this;

        double Deficit() =>
            CenterMinimumWidth - (available - (result.EffectiveSidebarWidth + result.EffectiveInspectorWidth));

        if (Deficit() <= 0)
        {
            return result;
        }

        if (!result.IsInspectorCollapsed)
        {
            result = result with
            {
                InspectorWidth = Math.Max(CueListInspectorMetrics.MinWidth, result.InspectorWidth - Deficit())
            };
            if (Deficit() <= 0)
            {
                return result;
            }

            result = result with { IsInspectorCollapsed = true };
            if (Deficit() <= 0)
            {
                return result;
            }
        }

        if (!result.IsSidebarCollapsed)
        {
            result = result with { SidebarWidth = Math.Max(SidebarMetrics.MinWidth, result.SidebarWidth - Deficit()) };
            if (Deficit() <= 0)
            {
                return result;
            }

            result = result with { IsSidebarCollapsed = true };
        }

        return result;
    }
}
