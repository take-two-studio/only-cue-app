using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace OnlyCue.App.Controls;

/// <summary>
/// WinUI panels have no automation peer, so a named region (the Start page,
/// an empty state) is invisible to UI Automation — to screen readers as much
/// as to the UI tests. These expose the panel as a Group, as SwiftUI's
/// <c>.accessibilityIdentifier</c> containers are on macOS.
/// </summary>
public sealed partial class GroupGrid : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);
}

/// <inheritdoc cref="GroupGrid"/>
public sealed partial class GroupStack : StackPanel
{
    protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);
}

internal sealed partial class GroupPeer(Microsoft.UI.Xaml.FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override string GetClassNameCore() => Owner.GetType().Name;

    protected override bool IsControlElementCore() => true;
}

/// <summary>A drawn surface (waveform, timeline breakdown) exposed as a
/// Custom control so it can be found and clicked by UI Automation.</summary>
internal sealed partial class SurfacePeer(Microsoft.UI.Xaml.FrameworkElement owner, string name) : FrameworkElementAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override string GetClassNameCore() => Owner.GetType().Name;

    protected override string GetNameCore() => name;

    protected override bool IsControlElementCore() => true;

    protected override bool IsKeyboardFocusableCore() => true;
}
