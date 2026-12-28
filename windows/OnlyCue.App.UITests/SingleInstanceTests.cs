using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;
using OnlyCue.Core.Document;

namespace OnlyCue.App.UITests;

/// <summary>
/// The scenarios of #933 against the real OnlyCue.exe: File Explorer starts
/// <c>OnlyCue.exe "document"</c> for a double-click. Each test uses its own
/// <c>--instance=</c>, so a copy the developer has open stays out of it.
/// </summary>
[Collection("ui")]
public sealed class SingleInstanceTests : IDisposable
{
    private readonly string _instance = "--instance=" + Guid.NewGuid().ToString("N");
    private readonly string _workDir = Directory.CreateTempSubdirectory("onlycue-instance-").FullName;

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    [UiFact]
    public void SecondLaunch_OpensItsDocumentInTheRunningCopy()
    {
        var first = MakeDocument("First.cuelist");
        var second = MakeDocument("第二幕 two.cuelist");
        using var app = AppSession.Launch(_instance, first);
        Assert.True(app.WaitUntil(() => Titles(app).Count == 1));

        LaunchAgain(app, second);

        Assert.True(app.WaitUntil(() => Titles(app).Count == 2), string.Join(" | ", Titles(app)));
        Assert.Contains(Titles(app), title => title.Contains("第二幕 two"));
    }

    [UiFact]
    public void SecondLaunch_OfAnOpenDocument_RestoresItsWindow()
    {
        var document = MakeDocument("First.cuelist");
        using var app = AppSession.Launch(_instance, document);
        Assert.True(app.WaitUntil(() => Titles(app).Count == 1));
        Windows(app).Single().Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Minimized);
        Assert.True(app.WaitUntil(() => State(app) == WindowVisualState.Minimized));

        LaunchAgain(app, document);

        Assert.True(app.WaitUntil(() => State(app) != WindowVisualState.Minimized));
        Assert.Single(Titles(app));
    }

    [UiFact]
    public void SecondLaunch_WithoutADocument_KeepsOneStartPage()
    {
        using var app = AppSession.Launch(_instance);
        Assert.True(app.WaitUntil(() => Windows(app).Count == 1));

        LaunchAgain(app);

        Assert.False(app.WaitUntil(() => Windows(app).Count != 1, TimeSpan.FromSeconds(2)));
    }

    [UiFact]
    public void Relaunch_StartsANewCopyInsteadOfHandingOver()
    {
        // A copy the developer has open is not ours to close.
        var before = Process.GetProcessesByName("OnlyCue").Select(p => p.Id).ToHashSet();
        using var app = AppSession.Launch(_instance, MakeDocument("First.cuelist"));
        app.Find("documentTitle");
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_COMMA);
        var picker = app.FindAnywhere("languagePicker").AsComboBox()!;
        picker.Select(picker.SelectedItem?.Text == picker.Items[1]?.Text ? 2 : 1);
        app.FindAnywhere("relaunchButton").AsButton().Invoke();

        Process? relaunched = null;
        try
        {
            Assert.True(app.WaitUntil(() =>
                (relaunched ??= Process.GetProcessesByName("OnlyCue").FirstOrDefault(p => p.Id != app.ProcessId && !before.Contains(p.Id))) is { } copy
                && HasWindow(app, copy.Id)));
            Assert.True(app.WaitUntil(() => Process.GetProcessesByName("OnlyCue").All(p => p.Id != app.ProcessId)));
        }
        finally
        {
            relaunched?.Kill();
            relaunched?.WaitForExit();
        }
    }

    private string MakeDocument(string name)
    {
        var path = Path.Combine(_workDir, name);
        File.WriteAllBytes(path, CueListDocument.EncodeModel(CueListDocument.CreateNew().Model));
        return path;
    }

    /// <summary>Starts OnlyCue.exe again and checks that it hands over and exits.</summary>
    private void LaunchAgain(AppSession app, params string[] documents)
    {
        using var running = Process.GetProcessById(app.ProcessId);
        var start = new ProcessStartInfo(running.MainModule!.FileName, ["--uitest", _instance, .. documents]);
        using var again = Process.Start(start)!;
        var exited = again.WaitForExit(TimeSpan.FromSeconds(10));
        if (!exited)
        {
            again.Kill();
        }

        Assert.True(exited, "the second launch kept running");
        Assert.Equal(0, again.ExitCode);
    }

    private static List<AutomationElement> Windows(AppSession app) =>
        [.. app.Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(app.ProcessId).And(cf.ByControlType(ControlType.Window)))];

    private static List<string> Titles(AppSession app) =>
        [.. Windows(app).Select(window => window.FindFirstDescendant(cf => cf.ByAutomationId("documentTitle"))?.Name).OfType<string>()];

    private static WindowVisualState State(AppSession app) =>
        Windows(app).Single().Patterns.Window.Pattern.WindowVisualState.Value;

    private static bool HasWindow(AppSession app, int processId) =>
        app.Automation.GetDesktop().FindFirstChild(cf => cf.ByProcessId(processId)) is not null;
}
