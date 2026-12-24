using System.Text.Json;
using OnlyCue.Core.AppModel.Workspace;

namespace OnlyCue.Core.Tests.AppModel.Workspace;

/// <summary>Ports <c>OnlyCueTests/PaneLayoutTests.swift</c> (including the
/// <c>SidebarWidthBridge</c> inset math) and
/// <c>OnlyCueTests/CueListInspectorMetricsTests.swift</c>'s width contract.</summary>
public sealed class PaneLayoutTests
{
    // MARK: - Defaults

    [Fact]
    public void Default_MatchesTheShippingWidths()
    {
        var layout = PaneLayout.Default;
        Assert.Equal(SidebarMetrics.IdealWidth, layout.SidebarWidth);
        Assert.False(layout.IsSidebarCollapsed);
        Assert.Equal(CueListInspectorMetrics.IdealWidth, layout.InspectorWidth);
        Assert.False(layout.IsInspectorCollapsed);
    }

    [Fact]
    public void InspectorMetrics_MatchTheDocumentedContract()
    {
        Assert.True(CueListInspectorMetrics.MinWidth < CueListInspectorMetrics.IdealWidth);
        Assert.True(CueListInspectorMetrics.IdealWidth < CueListInspectorMetrics.MaxWidth);
        Assert.Equal(340, CueListInspectorMetrics.MinWidth);
        Assert.Equal(360, CueListInspectorMetrics.IdealWidth);
        Assert.Equal(400, CueListInspectorMetrics.MaxWidth);
    }

    [Fact]
    public void SidebarMetrics_MatchTheDocumentedContract()
    {
        Assert.Equal(240, SidebarMetrics.MinWidth);
        Assert.Equal(240, SidebarMetrics.IdealWidth);
        Assert.Equal(320, SidebarMetrics.MaxWidth);
    }

    // MARK: - Clamping

    [Fact]
    public void Clamped_AtDesignWidth_IsUnchanged()
    {
        Assert.Equal(PaneLayout.Default, PaneLayout.Default.Clamped(1280));
    }

    [Fact]
    public void Clamped_JustInsideTheCentreFloor_IsUnchanged()
    {
        Assert.Equal(PaneLayout.Default, PaneLayout.Default.Clamped(1180));
    }

    [Fact]
    public void Clamped_SlightlyNarrow_ShrinksTheInspectorFirst()
    {
        var clamped = PaneLayout.Default.Clamped(1140);
        Assert.Equal(340, clamped.InspectorWidth);
        Assert.False(clamped.IsInspectorCollapsed);
        Assert.Equal(SidebarMetrics.IdealWidth, clamped.SidebarWidth);
    }

    [Fact]
    public void Clamped_BelowTheInspectorMinimum_CollapsesTheInspector()
    {
        var clamped = PaneLayout.Default.Clamped(1100);
        Assert.True(clamped.IsInspectorCollapsed);
        Assert.Equal(340, clamped.InspectorWidth);
        Assert.False(clamped.IsSidebarCollapsed);
    }

    [Fact]
    public void Clamped_VeryNarrow_ThenShrinksTheSidebar()
    {
        var clamped = PaneLayout.Default.Clamped(760);
        Assert.True(clamped.IsInspectorCollapsed);
        Assert.True(clamped.IsSidebarCollapsed);
    }

    [Fact]
    public void Clamped_NeverGrowsAPane()
    {
        var wide = PaneLayout.Default with { InspectorWidth = 340 };
        Assert.Equal(340, wide.Clamped(3000).InspectorWidth);
    }

    [Fact]
    public void Clamped_IsIdempotent()
    {
        var once = PaneLayout.Default.Clamped(1100);
        Assert.Equal(once, once.Clamped(1100));
    }

    [Fact]
    public void Clamped_ZeroAvailableWidth_DoesNotProduceNegativeWidths()
    {
        var clamped = PaneLayout.Default.Clamped(0);
        Assert.True(clamped.SidebarWidth >= 0);
        Assert.True(clamped.InspectorWidth >= 0);
    }

    [Fact]
    public void EffectiveWidths_AreZeroWhileCollapsed()
    {
        var collapsed = PaneLayout.Default with { IsSidebarCollapsed = true, IsInspectorCollapsed = true };
        Assert.Equal(0, collapsed.EffectiveSidebarWidth);
        Assert.Equal(0, collapsed.EffectiveInspectorWidth);
        Assert.Equal(SidebarMetrics.IdealWidth, PaneLayout.Default.EffectiveSidebarWidth);
    }

    // MARK: - Sidebar inset (#714)

    [Fact]
    public void DividerPosition_DerivesTheInsetFromTheLivePair_RatherThanHardcodingIt()
    {
        var inset = SidebarWidthBridge.Inset(measuredWidth: 292, dividerPosition: 300);
        Assert.Equal(8, inset);
        Assert.Equal(328, SidebarWidthBridge.DividerPosition(targetWidth: 320, inset: inset));
    }

    [Fact]
    public void DividerPosition_WithNoObservedPair_AppliesTheTargetUnadjusted()
    {
        Assert.Equal(300, SidebarWidthBridge.DividerPosition(targetWidth: 300, inset: null));
    }

    // MARK: - Codable

    [Fact]
    public void RoundTrip_PreservesEveryField()
    {
        var layout = PaneLayout.Default with { SidebarWidth = 300, IsInspectorCollapsed = true };
        var json = JsonSerializer.Serialize(layout);
        Assert.Equal(layout, JsonSerializer.Deserialize<PaneLayout>(json));
    }

    [Fact]
    public void Json_UsesTheSwiftPropertyNames()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(PaneLayout.Default));
        var names = json.RootElement.EnumerateObject().Select(property => property.Name).ToHashSet();
        Assert.Equal(
            new HashSet<string> { "sidebarWidth", "isSidebarCollapsed", "inspectorWidth", "isInspectorCollapsed" },
            names);
    }
}
