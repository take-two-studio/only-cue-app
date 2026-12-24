using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OnlyCue.Core.AppModel.Workspace;

namespace OnlyCue.App.Controls;

/// <summary>
/// A draggable pane edge (macOS <c>InspectorDivider</c> / the sidebar split):
/// an invisible hit area with a resize cursor. Reports the cumulative
/// horizontal translation since the press, measured against the window rather
/// than the divider (which moves as the pane resizes), so callers apply it to
/// the width captured at the start — adding it to the live width would compound.
/// </summary>
public sealed partial class PaneDivider : Grid
{
    private uint? _pointerId;
    private double _startX;
    private bool _dragging;

    public PaneDivider()
    {
        Width = InspectorDivider.HitAreaWidth;
        Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DSTransparent"];
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerEnded;
        PointerCaptureLost += OnPointerEnded;
    }

    /// <summary>The press: callers capture the pane's current width.</summary>
    public event EventHandler? DragStarted;

    /// <summary>The cumulative translation (DIPs, right is positive).</summary>
    public event EventHandler<double>? DragDelta;

    /// <summary>The release, with the final cumulative translation.</summary>
    public event EventHandler<double>? DragCompleted;

    protected override AutomationPeer OnCreateAutomationPeer() => new DividerPeer(this);

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer))
        {
            return;
        }

        _pointerId = e.Pointer.PointerId;
        _startX = point.Position.X;
        _dragging = false;
        DragStarted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId)
        {
            return;
        }

        var translation = e.GetCurrentPoint(null).Position.X - _startX;
        // A minimum distance of 1, not 0: a zero minimum would turn plain clicks
        // into drags (macOS InspectorDivider.minimumDragDistance).
        if (!_dragging && Math.Abs(translation) < InspectorDivider.MinimumDragDistance)
        {
            return;
        }

        _dragging = true;
        DragDelta?.Invoke(this, translation);
        e.Handled = true;
    }

    private void OnPointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerId != e.Pointer.PointerId)
        {
            return;
        }

        var translation = e.GetCurrentPoint(null).Position.X - _startX;
        _pointerId = null;
        ReleasePointerCapture(e.Pointer);
        // Judge the release by distance too: moves can be coalesced away, so a
        // drag may end without a single PointerMoved.
        var dragged = _dragging || Math.Abs(translation) >= InspectorDivider.MinimumDragDistance;
        DragCompleted?.Invoke(this, dragged ? translation : 0);
        _dragging = false;
        e.Handled = true;
    }

    private sealed partial class DividerPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Thumb;

        protected override string GetClassNameCore() => nameof(PaneDivider);

        protected override bool IsControlElementCore() => true;
    }
}
