using OnlyCue.Core.AppModel.Workspace;

namespace OnlyCue.Core.Tests.AppModel.Workspace;

/// <summary>
/// The drag rule of Swift <c>InspectorDivider</c>
/// (<c>OnlyCue/UI/Workspace/InspectorDivider.swift</c>), which has no XCTest of
/// its own: the width comes from the width at drag start (the translation is
/// cumulative), dragging left widens the right-hand inspector, and the result
/// stays inside the inspector's width contract.
/// </summary>
public sealed class InspectorDividerTests
{
    [Fact]
    public void DraggingLeft_WidensTheInspector()
    {
        Assert.Equal(380, InspectorDivider.Width(dragStartWidth: 360, translationX: -20));
    }

    [Fact]
    public void DraggingRight_NarrowsTheInspector()
    {
        Assert.Equal(350, InspectorDivider.Width(dragStartWidth: 360, translationX: 10));
    }

    [Fact]
    public void Width_IsClampedToTheInspectorContract()
    {
        Assert.Equal(CueListInspectorMetrics.MaxWidth, InspectorDivider.Width(360, -500));
        Assert.Equal(CueListInspectorMetrics.MinWidth, InspectorDivider.Width(360, 500));
    }

    [Fact]
    public void Drag_StartsAfterOnePoint_SoAClickStillSeeks()
    {
        Assert.Equal(1, InspectorDivider.MinimumDragDistance);
        Assert.Equal(12, InspectorDivider.HitAreaWidth);
    }
}
