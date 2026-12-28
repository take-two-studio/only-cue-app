using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace OnlyCue.App.Infrastructure;

/// <summary><c>AppWindow</c> sizes are physical pixels; OnlyCue's layout is in
/// DIPs (the macOS design widths). This converts at the window's DPI so a
/// 1280-wide design opens 1280 DIPs wide on a 150% display too.</summary>
public static partial class WindowSizing
{
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    public static double Scale(Window window)
    {
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    public static void ResizeDips(Window window, double width, double height)
    {
        var scale = Scale(window);
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(window.AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        var w = Math.Min((int)Math.Round(width * scale), area.Width);
        var h = Math.Min((int)Math.Round(height * scale), area.Height);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(w, h));
    }

    public static int Physical(Window window, double dips) => (int)Math.Round(dips * Scale(window));
}

/// <summary>Raises a window over other apps. <c>Window.Activate</c> alone does not
/// restore a minimized window or pass another app.</summary>
public static partial class WindowFocus
{
    public static void BringToFront(Window window)
    {
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        window.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);
}

/// <summary>Dark-only chrome (ADR-029/ADR-034): windows with the system title
/// bar get its dark variant regardless of the Windows app theme.</summary>
public static class WindowChrome
{
    public static void ApplyDark(Window window)
    {
        window.AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.Dark;
        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = ElementTheme.Dark;
        }
    }
}
