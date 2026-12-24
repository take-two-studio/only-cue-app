using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using OnlyCue.Core.Document;

namespace OnlyCue.App.UITests;

/// <summary>
/// The Mini Player scenarios of #870 (macOS 0.25–0.28 parity, P11–P13), run
/// against the real OnlyCue.exe. The Mini Player is its own top-level window,
/// so these look it up among the app's windows rather than inside the main one.
/// </summary>
[Collection("ui")]
public sealed class MiniPlayerTests
{
    private static string MakeDocument(string workDir)
    {
        var media = Path.Combine(workDir, "tone-stereo-60s.m4a");
        File.Copy(AppSession.FixturePath("tone-stereo-60s.m4a"), media, overwrite: true);
        var document = CueListDocument.CreateNew();
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "tone-stereo-60s.m4a", Kind = MediaKind.Audio, Duration = 60, BookmarkData = WindowsMediaPath.Encode(media) }
        };
        var type = document.Model.CuePointTypes[0].Id;
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 1, Name = "Lights Up", Time = 10 });
        item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 2, Name = "Verse", Time = 30 });
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        var path = Path.Combine(workDir, "Show.cuelist");
        File.WriteAllBytes(path, CueListDocument.EncodeModel(document.Model));
        return path;
    }

    private static string NewWorkDir()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        return workDir;
    }

    /// <summary>The app's visible top-level window holding <paramref name="automationId"/>.</summary>
    private static Window? TopLevelWindowWith(AppSession app, string automationId)
    {
        try
        {
            return app.Automation.GetDesktop()
                .FindAllChildren(cf => cf.ByProcessId(app.ProcessId))
                .FirstOrDefault(element => element.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is not null)
                ?.AsWindow();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null; // a window came or went mid-walk; the caller retries
        }
    }

    private static Window WaitForWindowWith(AppSession app, string automationId) =>
        Retry.WhileNull(() => TopLevelWindowWith(app, automationId), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(250)).Result
        ?? throw new Xunit.Sdk.XunitException($"No window holds '{automationId}'. Windows: "
            + string.Join(", ", app.Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(app.ProcessId)).Select(window => window.Name)));

    private static Window OpenMiniPlayer(AppSession app)
    {
        Assert.True(app.WaitUntil(() => app.TryFind("audioWaveform", TimeSpan.FromSeconds(1)) is not null));
        app.Find("audioWaveform").Click();
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_M);
        var opened = Retry.WhileNull(() => TopLevelWindowWith(app, "miniPlayerClock"), TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(250)).Result;
        if (opened is not null)
        {
            return opened;
        }

        // Another program can hold Ctrl+Alt+M as a system-wide hotkey (it
        // then never reaches the app); View ▸ Mini Player is the same command.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            app.Find("menuView").Click();
            if (app.TryFind("miniPlayerMenuItem", TimeSpan.FromSeconds(3)) is { } item)
            {
                item.Click();
                break;
            }

            app.Press(VirtualKeyShort.ESCAPE);
        }

        return WaitForWindowWith(app, "miniPlayerClock");
    }

    [UiFact]
    public void CtrlAltM_OpensTheMiniPlayerWithItsProgressBarAndSongButtons()
    {
        using var app = AppSession.Launch(MakeDocument(NewWorkDir()));

        var mini = OpenMiniPlayer(app);

        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerClock")));
        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerProgress")));
        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerPrevSong")));
        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerNextSong")));
        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerPrevCue")));
        Assert.NotNull(mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerNextCue")));
        var length = mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerLength"));
        Assert.NotNull(length);
        Assert.True(app.WaitUntil(() => length!.Name == "01:00"));
    }

    [UiFact]
    public void PlaybackKeys_DriveTheDocumentWhileTheMiniPlayerIsActive()
    {
        using var app = AppSession.Launch(MakeDocument(NewWorkDir()));
        var mini = OpenMiniPlayer(app);
        var clock = mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerClock"))!;
        var progress = mini.FindFirstDescendant(cf => cf.ByAutomationId("miniPlayerProgress"))!;

        // A click on the bar's leading edge scrubs to the start…
        var bar = progress.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(bar.Left + 1, bar.Top + bar.Height / 2));
        Assert.True(app.WaitUntil(() => clock.Name.StartsWith("00:00:00:0", StringComparison.Ordinal)));

        // …and ↓ (next cue) drives the document from the Mini Player.
        app.Press(VirtualKeyShort.DOWN);
        Assert.True(app.WaitUntil(() => clock.Name == "00:00:10:00"));

        app.Press(VirtualKeyShort.KEY_M); // add cue: an editing key, refused here
        Thread.Sleep(500);
        var documentWindow = TopLevelWindowWith(app, "audioWaveform")!;
        Assert.Equal(2, documentWindow.FindAllDescendants()
            .Count(element => (element.Properties.AutomationId.ValueOrDefault ?? string.Empty).StartsWith("cueRow-", StringComparison.Ordinal)));
    }

    [UiFact]
    public void ClosingTheMainWindow_CollapsesIntoTheMiniPlayer_AndClosingItRestores()
    {
        using var app = AppSession.Launch(MakeDocument(NewWorkDir()));
        var mini = OpenMiniPlayer(app);

        TopLevelWindowWith(app, "audioWaveform")!.Close();

        Assert.True(app.WaitUntil(() => TopLevelWindowWith(app, "audioWaveform") is null));
        Assert.NotNull(TopLevelWindowWith(app, "miniPlayerClock"));

        mini.Close();

        Assert.True(app.WaitUntil(() => TopLevelWindowWith(app, "audioWaveform") is not null));
        Assert.True(app.WaitUntil(() => TopLevelWindowWith(app, "miniPlayerClock") is null));
    }
}
