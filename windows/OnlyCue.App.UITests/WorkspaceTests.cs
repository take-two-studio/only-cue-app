using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace OnlyCue.App.UITests;

/// <summary>
/// The rearrangeable workspace (P9 / P10) against the real app — the Windows
/// mirror of the macOS <c>WorkspaceLayoutUITests</c> scenarios.
/// </summary>
[Collection("ui")]
public sealed class WorkspaceTests
{
    private static AppSession LaunchNewDocument()
    {
        var app = AppSession.Launch();
        app.Find("startNewProject").AsButton().Invoke();
        Assert.True(app.WaitUntil(() => app.TryFind("emptyPreview", TimeSpan.FromSeconds(1)) is not null));
        return app;
    }

    private static bool IsShown(AppSession app, string id) => app.TryFind(id, TimeSpan.FromMilliseconds(400)) is not null;

    /// <summary>Menu flyouts can live in their own popup window, so look in
    /// the main window first and then across the desktop.</summary>
    private static AutomationElement? FindAnywhere(AppSession app, string id) =>
        Retry.WhileNull(
            () => app.RefreshMainWindow().FindFirstDescendant(cf => cf.ByAutomationId(id))
                  ?? app.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result;

    private static void OpenWorkspaceMenu(AppSession app)
    {
        app.Find("menuView").Click();
        var workspace = FindAnywhere(app, "workspaceMenu");
        Assert.NotNull(workspace);
        workspace!.Click();
    }

    [UiFact]
    public void CtrlAltI_CollapsesAndRestoresTheInspector()
    {
        // Scenario: Given a document window with the inspector shown,
        // when I press Ctrl+Alt+I the inspector collapses, and pressing it again restores it.
        using var app = LaunchNewDocument();
        Assert.True(IsShown(app, "cueListPane"));
        Assert.True(IsShown(app, "inspectorDivider"));

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_I);
        Assert.True(app.WaitUntil(() => !IsShown(app, "cueListPane")));
        Assert.False(IsShown(app, "inspectorDivider"));

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_I);
        Assert.True(app.WaitUntil(() => IsShown(app, "cueListPane")));
    }

    [UiFact]
    public void EachEditorMode_RemembersWhetherTheInspectorIsCollapsed()
    {
        // Scenario: collapsing the inspector in Cue mode leaves Show mode's arrangement alone.
        using var app = LaunchNewDocument();
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_I);
        Assert.True(app.WaitUntil(() => !IsShown(app, "cueListPane")));

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_3);
        Assert.True(app.WaitUntil(() => IsShown(app, "cueListPane")));

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_1);
        Assert.True(app.WaitUntil(() => !IsShown(app, "cueListPane")));
    }

    [UiFact]
    public void ViewMenu_HasTheWorkspaceSubmenu_AndSaveAsAddsAPreset()
    {
        using var app = LaunchNewDocument();

        OpenWorkspaceMenu(app);
        Assert.NotNull(FindAnywhere(app, "workspacePreset.Default"));
        Assert.NotNull(FindAnywhere(app, "workspaceOverwriteMenuItem"));
        Assert.NotNull(FindAnywhere(app, "manageWorkspacesMenuItem"));
        Assert.NotNull(FindAnywhere(app, "workspaceResetMenuItem"));
        FindAnywhere(app, "workspaceSaveAsMenuItem")!.Click();

        var field = FindAnywhere(app, "workspaceNameField");
        Assert.NotNull(field);
        field!.Click();
        app.Type("Focus");
        FindAnywhere(app, "PrimaryButton")!.Click();
        Assert.True(app.WaitUntil(() => app.TryFind("workspaceNameSheet", TimeSpan.FromMilliseconds(300)) is null));

        OpenWorkspaceMenu(app);
        Assert.NotNull(FindAnywhere(app, "workspacePreset.Focus"));
        app.Press(VirtualKeyShort.ESCAPE);
        app.Press(VirtualKeyShort.ESCAPE);
    }
}
