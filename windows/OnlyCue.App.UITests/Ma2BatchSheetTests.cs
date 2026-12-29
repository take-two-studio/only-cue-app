using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using OnlyCue.Core.Document;

namespace OnlyCue.App.UITests;

/// <summary>Scenario: the user sees and changes the name that grandMA2 gets (#908).</summary>
[Collection("ui")]
public sealed class Ma2BatchSheetTests
{
    [UiFact]
    public void BatchSheet_ShowsAndEditsTheNameThatIsSent()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        var document = CueListDocument.CreateNew();
        foreach (var name in new[] { "夜曲 Live", "晴天 Live", "告白氣球" })
        {
            document.Model.Items.Add(new MediaItem
            {
                Id = Guid.NewGuid(),
                AlternateName = name,
                Media = new MediaReference { DisplayName = "song.wav", Duration = 60 },
                Cues = [new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Time = 1, Name = "Verse" }]
            });
        }

        var path = Path.Combine(workDir, "Show.cuelist");
        File.WriteAllBytes(path, CueListDocument.EncodeModel(document.Model));
        var ids = document.Model.Items.Select(item => item.Id.ToString("D").ToUpperInvariant()).ToList();

        using var app = AppSession.Launch(path);
        app.Find("menuFile").Click();
        app.FindAnywhere("batchSendToMA2MenuItem").Click();
        TextBox Name(int song) => app.FindAnywhere("ma2BatchName." + ids[song]).AsTextBox();
        string Warnings() => app.FindAnywhere("ma2BatchNameWarnings").Name;
        string[] WarningLines() => Warnings().Split('\n', '\r'); // in the language of the app

        Assert.Equal(["Live", "Live", "OnlyCue 3"], new[] { 0, 1, 2 }.Select(song => Name(song).Text));

        foreach (var id in ids)
        {
            var toggle = app.FindAnywhere("ma2BatchRowToggle." + id).AsCheckBox();
            if (toggle.IsChecked != true)
            {
                toggle.Click();
            }
        }

        Assert.True(app.WaitUntil(() => WarningLines().Length == 2 && Warnings().Contains("OnlyCue 3")), Warnings());

        Name(1).Focus();
        Name(1).Text = "Sunny & Live"; // not typed: an input method could change it
        app.Press(VirtualKeyShort.TAB);

        Assert.True(app.WaitUntil(() => Name(1).Text == "Sunny Live"), Name(1).Text);
        Assert.True(app.WaitUntil(() => WarningLines().Length == 1), Warnings());
    }

    [UiFact]
    public void PluginSheet_SaysThatCuesWillBeNumbered()
    {
        // Scenario: Export a plugin with unnumbered cues (#917).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        var media = Path.Combine(workDir, "tone-stereo-60s.m4a");
        File.Copy(AppSession.FixturePath("tone-stereo-60s.m4a"), media);
        var document = CueListDocument.CreateNew();
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "tone-stereo-60s.m4a", Kind = MediaKind.Audio, Duration = 60, BookmarkData = WindowsMediaPath.Encode(media) },
            Cues = [new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, Time = 1, Name = "Verse" }]
        };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        var path = Path.Combine(workDir, "Show.cuelist");
        File.WriteAllBytes(path, CueListDocument.EncodeModel(document.Model));

        using var app = AppSession.Launch(path);
        app.Find("menuFile").Click();
        app.FindAnywhere("exportMA2PluginMenuItem").Patterns.Invoke.Pattern.Invoke();

        var note = app.FindAnywhere("ma2AutoNumberNote");
        Assert.Contains("1", note.Name);
        Assert.False(note.IsOffscreen);
    }
}
