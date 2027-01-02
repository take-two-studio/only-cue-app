using System.Diagnostics;
using System.Reflection;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace OnlyCue.App.UITests;

/// <summary>
/// Launches the real OnlyCue.exe under UI Automation. Mirrors the macOS
/// XCUITest launch handlers: <c>--uitest</c> gives the app an in-memory
/// settings store and suppresses the first-launch sheet and update check, so a
/// run never depends on (or pollutes) the developer's settings.
/// </summary>
public sealed class AppSession : IDisposable
{
    private readonly Application _app;
    private readonly string _workDir;

    private AppSession(Application app, UIA3Automation automation, Window window, string workDir)
    {
        _app = app;
        Automation = automation;
        MainWindow = window;
        _workDir = workDir;
    }

    public UIA3Automation Automation { get; }

    public Window MainWindow { get; private set; }

    public string WorkDir => _workDir;

    /// <summary>For finding the app's other top-level windows (Mini Player).</summary>
    public int ProcessId => _app.ProcessId;

    /// <summary>A new folder for the documents of a test.</summary>
    public static string NewWorkDir()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        return workDir;
    }

    public static AppSession Launch(params string[] extraArgs)
    {
        var exe = LocateExe(Environment.GetEnvironmentVariable("ONLYCUE_EXE"));
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-uitest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        var args = string.Join(' ', new[] { "--uitest" }.Concat(extraArgs).Select(Quote));
        var start = new ProcessStartInfo(exe, args) { WorkingDirectory = workDir, UseShellExecute = false };
        var app = Application.Launch(start);
        var automation = new UIA3Automation();
        var window = Retry.WhileNull(
            () => app.GetMainWindow(automation, TimeSpan.FromSeconds(2)),
            TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(250)).Result
            ?? throw new InvalidOperationException("OnlyCue main window did not appear.");
        window.Focus();
        return new AppSession(app, automation, window, workDir);
    }

    /// <summary>Re-reads the top-level window (the start page and a document
    /// share one window, but its title changes).</summary>
    public Window RefreshMainWindow()
    {
        MainWindow = _app.GetMainWindow(Automation, TimeSpan.FromSeconds(5)) ?? MainWindow;
        return MainWindow;
    }

    public AutomationElement Find(string automationId, TimeSpan? timeout = null) =>
        TryFind(automationId, timeout)
        ?? throw new Xunit.Sdk.XunitException($"Element '{automationId}' not found.");

    public AutomationElement? TryFind(string automationId, TimeSpan? timeout = null) =>
        Retry.WhileNull(
            () => RefreshMainWindow().FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            timeout ?? TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;

    /// <summary>Finds an element in any of the app's top-level windows. WinUI 3
    /// menus, flyouts and context menus are windowed popups — separate top-level
    /// windows, not descendants of the main window.</summary>
    public AutomationElement FindAnywhere(string automationId, TimeSpan? timeout = null) =>
        Retry.WhileNull(
            () => Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(automationId).And(cf.ByProcessId(ProcessId))),
            timeout ?? TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new Xunit.Sdk.XunitException($"Element '{automationId}' not found in any window.");

    /// <summary>No window of the app shows the element. A window that closes during the
    /// search proves nothing, so that counts as not gone yet.</summary>
    public bool IsGone(string automationId)
    {
        try
        {
            return Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(automationId).And(cf.ByProcessId(ProcessId))) is null;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or FlaUI.Core.Exceptions.ElementNotAvailableException)
        {
            return false;
        }
    }

    public IReadOnlyList<AutomationElement> FindAllByIdPrefix(string prefix) =>
        RefreshMainWindow().FindAllDescendants()
            .Where(element => SafeId(element).StartsWith(prefix, StringComparison.Ordinal))
            .ToList();

    /// <summary>The automation id of what has the focus in the app, or an empty string.</summary>
    public string FocusedId()
    {
        try
        {
            var focused = Automation.FocusedElement();
            return focused.Properties.ProcessId.ValueOrDefault == ProcessId ? SafeId(focused) : string.Empty;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or FlaUI.Core.Exceptions.ElementNotAvailableException)
        {
            return string.Empty; // it went away meanwhile
        }
    }

    public void Press(VirtualKeyShort key) => Keyboard.Type(key);

    public void Chord(params VirtualKeyShort[] keys)
    {
        using (Keyboard.Pressing(keys[..^1]))
        {
            Keyboard.Type(keys[^1]);
        }
    }

    public void Type(string text) => Keyboard.Type(text);

    public bool WaitUntil(Func<bool> condition, TimeSpan? timeout = null) =>
        Retry.WhileFalse(condition, timeout ?? TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;

    public static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlyCue", "Resources", "UITestFixtures", name)))
        {
            dir = dir.Parent;
        }

        return dir is null
            ? throw new FileNotFoundException(name)
            : Path.Combine(dir.FullName, "OnlyCue", "Resources", "UITestFixtures", name);
    }

    public void Dispose()
    {
        try
        {
            _app.Close();
            if (!_app.HasExited)
            {
                _app.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }

        Automation.Dispose();
        _app.Dispose();
        try
        {
            Directory.Delete(_workDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string SafeId(AutomationElement element)
    {
        try
        {
            return element.Properties.AutomationId.ValueOrDefault ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Quote(string arg) => arg.Contains(' ') ? $"\"{arg}\"" : arg;

    /// <summary>The app that was built together with these tests (#972).</summary>
    internal static string BuiltExe { get; } = typeof(AppSession).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "AppUnderTest").Value!;

    internal static string LocateExe(string? fromEnv)
    {
        var exe = string.IsNullOrEmpty(fromEnv) ? BuiltExe : fromEnv;
        return File.Exists(exe)
            ? exe
            : throw new FileNotFoundException($"No app to test at '{exe}'. Build the UI tests again, or correct ONLYCUE_EXE if it is set.");
    }
}

/// <summary>A fact that runs only when <c>ONLYCUE_UI_TESTS=1</c>: UI tests take
/// over the screen, so <c>dotnet test</c> in CI and on the Mac stays headless.</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ONLYCUE_UI_TESTS") != "1")
        {
            Skip = "UI test: set ONLYCUE_UI_TESTS=1 to run (takes over the screen).";
        }
    }
}

/// <summary>UI tests share one screen, so they never run in parallel.</summary>
[CollectionDefinition("ui", DisableParallelization = true)]
public sealed class UiCollection;
