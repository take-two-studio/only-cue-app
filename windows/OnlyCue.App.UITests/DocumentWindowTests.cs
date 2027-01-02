using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using OnlyCue.Core.Document;

namespace OnlyCue.App.UITests;

/// <summary>
/// The user-visible scenarios of #870, run against the real OnlyCue.exe
/// (BDD — CLAUDE.md "acceptance criteria … mirrored in UI tests").
/// Run with <c>ONLYCUE_UI_TESTS=1 dotnet test windows/OnlyCue.App.UITests</c>.
/// </summary>
[Collection("ui")]
public sealed class DocumentWindowTests
{
    /// <summary>Copies a fixture next to a fresh document and returns the
    /// document path, so the media resolves by sibling file name (ADR-036).</summary>
    private static string MakeDocument(string workDir, Action<CueListDocument>? configure = null)
    {
        var media = Path.Combine(workDir, "tone-stereo-60s.m4a");
        File.Copy(AppSession.FixturePath("tone-stereo-60s.m4a"), media, overwrite: true);
        var document = CueListDocument.CreateNew();
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "tone-stereo-60s.m4a", Kind = MediaKind.Audio, Duration = 60, BookmarkData = WindowsMediaPath.Encode(media) }
        };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        configure?.Invoke(document);
        var path = Path.Combine(workDir, "Show.cuelist");
        File.WriteAllBytes(path, CueListDocument.EncodeModel(document.Model));
        return path;
    }

    private static string Clock(AppSession app) => app.Find("playheadClock").Name;

    private static bool MovesOn(AppSession app, string from) =>
        app.WaitUntil(() => string.CompareOrdinal(Clock(app), from) > 0, TimeSpan.FromSeconds(2));

    /// <summary>Play does nothing until the clip has loaded. Returns the clock from before.</summary>
    private static string StartPlaying(AppSession app)
    {
        var start = Clock(app);
        Assert.True(app.WaitUntil(() =>
        {
            app.Find("playPauseButton").AsButton().Invoke();
            return MovesOn(app, start);
        }));
        return start;
    }

    [UiFact]
    public void Escape_ClosesWhatIsOpen_BeforeItStopsPlayback()
    {
        // Stop returns to the start (#920), so closing a menu must not trigger it mid-show.
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        var start = StartPlaying(app);

        app.Find("menuFile").Click();
        app.FindAnywhere("settingsMenuItem");
        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => app.IsGone("settingsMenuItem")));
        Assert.True(MovesOn(app, Clock(app)), Clock(app));

        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => Clock(app) == start), Clock(app));
    }

    [UiFact]
    public void Space_AtTheEndOfAVideo_DoesNotStartItOver()
    {
        // A stray key must not start a song over during a show (#975).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document =>
        {
            var video = Path.Combine(workDir, "silent-video-90s.mov");
            File.Copy(AppSession.FixturePath("silent-video-90s.mov"), video);
            var item = document.Model.Items[0];
            item.Media = new MediaReference { DisplayName = "silent-video-90s.mov", Kind = MediaKind.Video, Duration = 90, BookmarkData = WindowsMediaPath.Encode(video) };
            var type = document.Model.CuePointTypes[0].Id;
            item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 1, Name = "Verse", Time = 10 });
            item.Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 2, Name = "Last", Time = 89 });
        }));
        StartPlaying(app);
        app.Press(VirtualKeyShort.DOWN);
        Assert.True(app.WaitUntil(() => string.CompareOrdinal(Clock(app), "00:00:10:00") >= 0), Clock(app));
        app.Press(VirtualKeyShort.DOWN);
        Assert.True(app.WaitUntil(() => Clock(app) == "00:01:30:00"), Clock(app));

        app.Press(VirtualKeyShort.SPACE);
        Thread.Sleep(1000);
        Assert.Equal("00:01:30:00", Clock(app));

        app.Press(VirtualKeyShort.UP);
        Assert.True(app.WaitUntil(() => Clock(app) == "00:00:10:00"), Clock(app));
        app.Press(VirtualKeyShort.SPACE);
        Assert.True(app.WaitUntil(() => string.CompareOrdinal(Clock(app), "00:00:10:00") > 0), Clock(app));
    }

    [UiFact]
    public void Launch_WithoutADocument_ShowsTheStartPage()
    {
        using var app = AppSession.Launch();

        Assert.NotNull(app.Find("startView"));
        Assert.NotNull(app.Find("startNewProject"));
    }

    [UiFact]
    public void NewProject_OpensAnEmptyDocumentWindow()
    {
        using var app = AppSession.Launch();

        app.Find("startNewProject").AsButton().Invoke();

        Assert.True(app.WaitUntil(() => app.TryFind("emptyPreview", TimeSpan.FromSeconds(1)) is not null));
        Assert.NotNull(app.Find("cueListEmptyState"));
    }

    [UiFact]
    public void OpenAMacDocument_ListsItsMediaAndCues()
    {
        // Scenario: open a macOS document on Windows
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        var path = MakeDocument(workDir, document =>
        {
            var type = document.Model.CuePointTypes[0].Id;
            document.Model.Items[0].Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 1, Name = "Lights Up", Time = 2 });
            document.Model.Items[0].Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = type, CueNumber = 2, Name = "Verse", Time = 5 });
        });

        using var app = AppSession.Launch(path);

        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 2));
        Assert.Single(app.FindAllByIdPrefix("mediaRow-"));
        Assert.Contains("Show.cuelist", app.Find("documentTitle").Name);
    }

    [UiFact]
    public void AddCueKey_AddsACueAtThePlayhead_AndUndoRemovesIt()
    {
        // Scenario: plan cues against media
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        Assert.True(app.WaitUntil(() => app.TryFind("audioWaveform", TimeSpan.FromSeconds(1)) is not null));
        app.Find("audioWaveform").Click();

        app.Press(VirtualKeyShort.KEY_M);

        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 1));
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 0));
    }

    [UiFact]
    public void ShowMode_RefusesCueCreationAndShowsGo()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        app.Find("audioWaveform").Click();

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_3);
        Assert.True(app.WaitUntil(() => app.TryFind("showGoButton", TimeSpan.FromSeconds(1)) is not null));
        app.Press(VirtualKeyShort.KEY_M);

        Assert.Empty(app.FindAllByIdPrefix("cueRow-"));
        Assert.Contains("Show", app.Find("editorModeSubtitle").Name);
    }

    [UiFact]
    public void ShortcutsBehindADialog_LeaveTheDocumentAlone()
    {
        // The dialog has the keyboard (#961).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        int Cues() => app.FindAllByIdPrefix("cueRow-").Count;
        bool InShowMode() => app.Find("editorModeSubtitle").Name.Contains("Show", StringComparison.Ordinal);
        app.Find("audioWaveform").Click();
        app.Press(VirtualKeyShort.KEY_M);
        Assert.True(app.WaitUntil(() => Cues() == 1));
        app.Find("menuTools").Click();
        app.FindAnywhere("manageTypesMenuItem").Click();
        app.FindAnywhere("typeManagementSheet");

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_3);
        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => app.IsGone("typeManagementSheet")));

        Assert.Equal(1, Cues());
        Assert.False(InShowMode());

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_3);
        Assert.True(app.WaitUntil(InShowMode));
    }

    [UiFact]
    public void ReturnAndSpace_BelongToADialog_InShowMode()
    {
        // Return is GO and Space is Play: confirming a dialog must not run the show (#961).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        string Clock() => app.Find("playheadClock").Name;
        void OpenDialog()
        {
            app.Find("menuHelp").Click();
            app.FindAnywhere("keyboardShortcutsMenuItem").Patterns.Invoke.Pattern.Invoke();
            app.FindAnywhere("shortcutReferenceSheet");
        }

        app.Find("editorModeShow").Click();
        app.Find("showGoButton");
        var start = Clock();

        OpenDialog();
        app.Press(VirtualKeyShort.RETURN);
        Assert.True(app.WaitUntil(() => app.IsGone("shortcutReferenceSheet")));
        Assert.Equal(start, Clock());

        OpenDialog();
        app.Press(VirtualKeyShort.SPACE);
        Thread.Sleep(700);
        Assert.Equal(start, Clock());
        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => app.IsGone("shortcutReferenceSheet")));

        app.Press(VirtualKeyShort.RETURN);
        Assert.True(app.WaitUntil(() => string.CompareOrdinal(Clock(), "00:00:10:00") >= 0), Clock());
    }

    [UiFact]
    public void HoldingEscapeInADialog_IsNotStopOnceItCloses()
    {
        // The keyboard repeats a held key, and Stop sends a running show back to the start.
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        string Clock() => app.Find("playheadClock").Name;
        bool IsPast(string time) => string.CompareOrdinal(Clock(), time) >= 0;
        app.Find("audioWaveform").Click();
        Assert.True(app.WaitUntil(() =>
        {
            app.Press(VirtualKeyShort.DOWN);
            return app.WaitUntil(() => IsPast("00:00:10:00"), TimeSpan.FromSeconds(1));
        }), Clock());
        app.Find("menuHelp").Click();
        app.FindAnywhere("keyboardShortcutsMenuItem").Patterns.Invoke.Pattern.Invoke();
        app.FindAnywhere("shortcutReferenceSheet");

        try
        {
            for (var repeat = 0; repeat < 40; repeat++)
            {
                Keyboard.Press(VirtualKeyShort.ESCAPE);
                Thread.Sleep(30);
            }

            Assert.True(app.WaitUntil(() => app.IsGone("shortcutReferenceSheet")));
            Assert.True(IsPast("00:00:10:00"), Clock());
        }
        finally
        {
            Keyboard.Release(VirtualKeyShort.ESCAPE);
        }

        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => !IsPast("00:00:10:00")), Clock());
    }

    [UiFact]
    public void GoAfterADialog_OpensNoMenu_SoEscapeStops()
    {
        // The dialog gives the focus back to the menu bar, which Return opens as well (#992).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        string Clock() => app.Find("playheadClock").Name;
        bool IsPast(string time) => string.CompareOrdinal(Clock(), time) >= 0;
        app.Find("editorModeShow").Click();
        app.Find("menuTools").Click();
        app.FindAnywhere("manageTypesMenuItem").Click();
        app.FindAnywhere("typeManagementSheet");
        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => app.IsGone("typeManagementSheet")));

        app.Press(VirtualKeyShort.RETURN);
        Assert.True(app.WaitUntil(() => IsPast("00:00:10:00")), Clock());
        Thread.Sleep(500);
        Assert.True(app.WaitUntil(() => app.IsGone("manageTypesMenuItem")));

        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => !IsPast("00:00:10:00"), TimeSpan.FromSeconds(3)), Clock());
    }

    [UiFact]
    public void PlaybackKeys_OpenNoMenu_WhereverTheFocusWasLeft()
    {
        // A new window and a finished menu command used to leave the focus on the menu bar (#992).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        bool MenuIsOpen() => !app.IsGone("newMenuItem") || !app.IsGone("miniPlayerMenuItem");
        string Clock() => app.Find("playheadClock").Name;
        bool Moves()
        {
            var from = Clock();
            return app.WaitUntil(() => Clock() != from, TimeSpan.FromSeconds(1));
        }

        void AssertSpaceOnlyToggles(string after)
        {
            var played = Moves();
            app.Press(VirtualKeyShort.SPACE);
            Thread.Sleep(500);
            Assert.True(app.WaitUntil(() => !MenuIsOpen()), after);
            Assert.True(Moves() != played, after);
        }

        // No click, which would move the focus. Space does nothing until the clip has loaded.
        Assert.True(app.WaitUntil(() =>
        {
            app.Press(VirtualKeyShort.SPACE);
            return Moves();
        }));
        Assert.True(app.WaitUntil(() => !MenuIsOpen()), "new window");

        // The breakdown hides the waveform, which has the focus by default.
        foreach (var command in new[] { "showModeMenuItem", "showTimelineBreakdownMenuItem" })
        {
            app.Find("menuView").Click();
            app.FindAnywhere(command).Patterns.Toggle.Pattern.Toggle();
            Assert.True(app.WaitUntil(() => !MenuIsOpen()));
            AssertSpaceOnlyToggles(command);
        }

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_B);
        app.Find("audioWaveform");
        AssertSpaceOnlyToggles("breakdown hidden by its shortcut");

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_B);
        app.Find("timelineBreakdownArea");
        AssertSpaceOnlyToggles("breakdown shown by its shortcut");
    }

    [UiFact]
    public void HidingWhatHasTheFocus_GivesItToTheTimeline()
    {
        // WinUI would move it to the next control, such as a menu or a transport button (#992).
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        void AssertFocus(string id, string after) => Assert.True(
            app.WaitUntil(() => app.FocusedId() == id, TimeSpan.FromSeconds(3)), $"{after}: '{app.FocusedId()}'");
        void ToggleBreakdown() => app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_B);
        app.Find("audioWaveform").Click();
        AssertFocus("audioWaveform", "click");

        ToggleBreakdown();
        AssertFocus("timelineBreakdownArea", "breakdown shown");
        ToggleBreakdown();
        AssertFocus("audioWaveform", "breakdown hidden");

        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 1));
        app.FindAllByIdPrefix("cueNumber-")[0].Click(); // a row reports a wrong place to click
        Assert.True(app.WaitUntil(() => app.FocusedId().StartsWith("cueNumber-", StringComparison.Ordinal)), app.FocusedId());
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_2);
        AssertFocus("audioWaveform", "cue list replaced by the lyrics");
    }

    [UiFact]
    public void Space_WithTheFocusOnThePlayButton_TogglesOnce()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        string Clock() => app.Find("playheadClock").Name;
        bool Moves()
        {
            var from = Clock();
            return app.WaitUntil(() => Clock() != from, TimeSpan.FromSeconds(1));
        }

        // Play does nothing until the clip has loaded.
        Assert.True(app.WaitUntil(() =>
        {
            app.Find("playPauseButton").Click();
            return Moves();
        }));

        app.Press(VirtualKeyShort.SPACE);
        Thread.Sleep(300);
        Assert.False(Moves());

        app.Press(VirtualKeyShort.SPACE);
        Assert.True(Moves());
    }

    [UiFact]
    public void F1_OpensTheShortcutList_Once()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        app.Find("audioWaveform").Click();

        try
        {
            // A press without a release is what the keyboard repeats.
            for (var repeat = 0; repeat < 5; repeat++)
            {
                Keyboard.Press(VirtualKeyShort.F1);
                Thread.Sleep(30);
            }
        }
        finally
        {
            Keyboard.Release(VirtualKeyShort.F1);
        }

        app.FindAnywhere("shortcutReferenceSheet");

        app.Press(VirtualKeyShort.ESCAPE);
        Assert.True(app.WaitUntil(() => app.IsGone("shortcutReferenceSheet")));
        Thread.Sleep(700);
        Assert.True(app.IsGone("shortcutReferenceSheet"), "a second list opened");
    }

    [UiFact]
    public void DeleteAndBackspace_RemoveTheSelectedCues_ButNotInShowMode()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        bool HasCues(int count) => app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == count, TimeSpan.FromSeconds(3));
        app.Find("audioWaveform").Click();
        Assert.True(HasCues(1));

        foreach (var key in new[] { VirtualKeyShort.BACK, VirtualKeyShort.DELETE })
        {
            app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            app.Press(key);
            Assert.True(HasCues(0), key.ToString());
            app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
            Assert.True(HasCues(1), $"undo {key}");
        }

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_3);
        app.Find("showGoButton");
        app.Press(VirtualKeyShort.DELETE);
        Thread.Sleep(500);
        Assert.True(HasCues(1), "Show mode");
    }

    private static System.Drawing.Point Center(AutomationElement element)
    {
        var box = element.BoundingRectangle;
        return new System.Drawing.Point(box.Left + (box.Width / 2), box.Top + (box.Height / 2));
    }

    [UiFact]
    public void Delete_KeepsTheSelectedCues_WhenItIsMeantForSomethingElse()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        bool HasCues(int count) => app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == count, TimeSpan.FromSeconds(3));
        void AssertKept(string when)
        {
            Thread.Sleep(400);
            Assert.True(HasCues(1), when);
        }

        app.Find("audioWaveform").Click();
        Assert.True(HasCues(1));
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);

        app.Chord(VirtualKeyShort.SHIFT, VirtualKeyShort.BACK); // Windows takes Shift off a simulated Delete
        AssertKept("Shift");

        app.Find("menuEdit").Click();
        app.FindAnywhere("undoMenuItem");
        app.Press(VirtualKeyShort.DELETE);
        app.Press(VirtualKeyShort.ESCAPE);
        AssertKept("menu open");

        Mouse.MoveTo(Center(app.Find("playheadClock")));
        Mouse.Down();
        app.Press(VirtualKeyShort.DELETE);
        Mouse.Up();
        AssertKept("mouse button down");

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_2);
        app.Press(VirtualKeyShort.DELETE);
        Thread.Sleep(400);
        app.Find("menuEdit").Click();
        Assert.False(app.FindAnywhere("deleteCuesMenuItem").IsEnabled);
        app.Press(VirtualKeyShort.ESCAPE);
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_1);
        AssertKept("Lyric mode");

        app.Press(VirtualKeyShort.DELETE);
        Assert.True(HasCues(0), "still selected");
    }

    [UiFact]
    public void Delete_RemovesTheSelectedCues_WhileTheMediaListHasTheFocus()
    {
        // The focus stays on a song that was just picked, and Ctrl+A does not move it.
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir, document => document.Model.Items[0].Cues.Add(
            new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Name = "Verse", Time = 10 })));
        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 1));
        Mouse.Click(Center(app.FindAllByIdPrefix("mediaRow-")[0])); // a row reports a wrong place to click
        Assert.True(app.WaitUntil(() => app.FocusedId().StartsWith("mediaRow-", StringComparison.Ordinal)), app.FocusedId());

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        app.Press(VirtualKeyShort.DELETE);

        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 0));
    }

    /// <summary>A project with <paramref name="songs"/> songs, all from one file.</summary>
    private static string MakeSetlist(string workDir, int songs) => MakeDocument(workDir, document =>
    {
        for (var number = 2; number <= songs; number++)
        {
            var song = document.Model.Items[0].DeepClone();
            song.Id = Guid.NewGuid();
            song.AlternateName = $"Song {number}";
            document.Model.Items.Add(song);
        }
    });

    [UiFact]
    public void ShowMode_GraysOutWhatItRefuses_InTheMediaList()
    {
        // Show mode refused these before, but they still looked available (#940).
        using var app = AppSession.Launch(MakeSetlist(AppSession.NewWorkDir(), songs: 2));
        string[] editing = ["mediaContextEdit", "mediaContextColor", "mediaContextSourceAudio", "mediaContextRemove"];
        string[] always = ["mediaContextReveal", "mediaContextRelink"];
        void AssertEditing(bool isEnabled)
        {
            Assert.True(app.WaitUntil(() => app.Find("importMediaButton").IsEnabled == isEnabled), "import button");
            app.Find("menuFile").Click();
            Assert.Equal(isEnabled, app.FindAnywhere("importMediaMenuItem").IsEnabled);
            app.Press(VirtualKeyShort.ESCAPE);
            Assert.True(app.WaitUntil(() => app.IsGone("importMediaMenuItem")));

            Mouse.RightClick(Center(app.FindAllByIdPrefix("mediaRow-")[1]));
            Assert.All(editing, id => Assert.True(app.FindAnywhere(id).IsEnabled == isEnabled, id));
            Assert.All(always, id => Assert.True(app.FindAnywhere(id).IsEnabled, id));
            app.Press(VirtualKeyShort.ESCAPE);
            Assert.True(app.WaitUntil(() => app.IsGone("mediaContextEdit")));
        }

        AssertEditing(isEnabled: true);
        app.Find("editorModeShow").Click();
        AssertEditing(isEnabled: false);
        app.Find("editorModeCue").Click();
        AssertEditing(isEnabled: true);
    }

    [UiFact]
    public void EditMedia_Closes_WhenShowModeStarts()
    {
        using var app = AppSession.Launch(MakeSetlist(AppSession.NewWorkDir(), songs: 2));
        Mouse.RightClick(Center(app.FindAllByIdPrefix("mediaRow-")[1]));
        app.FindAnywhere("mediaContextEdit").Click();
        app.FindAnywhere("mediaEditAlternateName").AsTextBox().Text = "Draft";

        // Keys and the mouse do not reach the window behind a dialog, but assistive technology does.
        app.Find("editorModeShow").AsToggleButton().Toggle();

        Assert.True(app.WaitUntil(() => app.IsGone("mediaEditSheet")));
        Assert.Contains("Show", app.Find("editorModeSubtitle").Name);
        Assert.Equal("Song 2", app.FindAllByIdPrefix("mediaRow-")[1].Name);
    }

    [UiFact]
    public void EditMedia_RenamesTheSong_InTheMediaList()
    {
        // The name is also what assistive technology reads for the row.
        using var app = AppSession.Launch(MakeSetlist(AppSession.NewWorkDir(), songs: 2));
        Mouse.RightClick(Center(app.FindAllByIdPrefix("mediaRow-")[1]));
        app.FindAnywhere("mediaContextEdit").Click();
        app.FindAnywhere("mediaEditAlternateName").AsTextBox().Text = "Encore";
        app.FindAnywhere("PrimaryButton").AsButton().Invoke();

        Assert.True(app.WaitUntil(() => app.IsGone("mediaEditSheet")));
        Assert.Equal("Encore", app.FindAllByIdPrefix("mediaRow-")[1].Name);
    }

    [UiFact]
    public void TheActiveSong_StaysSelected_WhenItIsCtrlClicked()
    {
        // The selection is all that shows which song is loaded.
        using var app = AppSession.Launch(MakeSetlist(AppSession.NewWorkDir(), songs: 2));
        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("mediaRow-").Count == 2));
        bool IsSelected() => app.FindAllByIdPrefix("mediaRow-")[0].Patterns.SelectionItem.Pattern.IsSelected.Value;
        Assert.True(app.WaitUntil(IsSelected));

        using (Keyboard.Pressing(VirtualKeyShort.CONTROL))
        {
            Mouse.Click(Center(app.FindAllByIdPrefix("mediaRow-")[0]));
        }

        Assert.True(app.WaitUntil(() => app.FocusedId().StartsWith("mediaRow-", StringComparison.Ordinal)), app.FocusedId());
        Thread.Sleep(500);
        Assert.True(IsSelected(), "Ctrl and a click");
        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.SPACE);
        Thread.Sleep(500);
        Assert.True(IsSelected(), "Ctrl+Space");
    }

    [UiFact]
    public void ShowMode_KeepsThePlayingSongSelected_WhenAnotherOneIsClicked()
    {
        using var app = AppSession.Launch(MakeSetlist(AppSession.NewWorkDir(), songs: 40));
        var list = app.Find("mediaList");
        double Scrolled() => list.Patterns.Scroll.Pattern.VerticalScrollPercent.Value;
        AutomationElement Song(string name) => app.FindAllByIdPrefix("mediaRow-").Single(row => row.Name == name);
        bool IsSelected(string name) => Song(name).Patterns.SelectionItem.Pattern.IsSelected.Value;
        void ScrollToEnd()
        {
            list.Patterns.Scroll.Pattern.SetScrollPercent(-1, 100);
            Assert.True(app.WaitUntil(() => Scrolled() > 99 && app.FindAllByIdPrefix("mediaRow-").Any(row => row.Name == "Song 39")));
        }

        app.Find("editorModeShow").Click();
        var start = StartPlaying(app);
        ScrollToEnd();

        Mouse.Click(Center(Song("Song 39")));
        Thread.Sleep(700);

        Assert.True(MovesOn(app, Clock(app)), "playback goes on");
        Assert.True(Scrolled() > 99, $"the list scrolled to {Scrolled()}");
        Assert.False(IsSelected("Song 39"));
        list.Patterns.Scroll.Pattern.SetScrollPercent(-1, 0);
        Assert.True(app.WaitUntil(() => IsSelected("tone-stereo-60s.m4a")), "the playing song is selected");

        app.Find("playPauseButton").AsButton().Invoke();
        Thread.Sleep(300);
        ScrollToEnd();
        Mouse.Click(Center(Song("Song 39"))); // the same one again, which now switches to it
        string Active() => app.Find("activeMediaNameHeader").Name;
        Assert.True(app.WaitUntil(() => Active() == "Song 39" && Clock(app) == start), $"{Active()} at {Clock(app)}");
        Assert.True(IsSelected("Song 39"));
        Assert.True(Scrolled() > 99, $"the list scrolled to {Scrolled()}"); // (#1004)

        app.Find("editorModeCue").Click();
        app.Press(VirtualKeyShort.KEY_M);
        Assert.True(app.WaitUntil(() => app.FindAllByIdPrefix("cueRow-").Count == 1));
        Assert.True(Scrolled() > 99, $"a new cue scrolled the list to {Scrolled()}");
    }

    [UiFact]
    public void TheFolderItWasStartedFrom_CanBeMoved()
    {
        // File Explorer starts the app in the folder of a double-clicked document, and Windows
        // keeps the current folder open. Then a bundle could not replace itself (#978).
        using var app = AppSession.Launch();
        var moved = app.WorkDir + "-moved";

        Directory.Move(app.WorkDir, moved);
        Directory.Move(moved, app.WorkDir);
    }

    [UiFact]
    public void Space_TogglesPlayback()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        app.Find("audioWaveform").Click();
        Thread.Sleep(300);
        var before = app.Find("currentTimeReadout").Name;
        Thread.Sleep(800);
        Assert.Equal(before, app.Find("currentTimeReadout").Name); // paused: the readout holds

        app.Press(VirtualKeyShort.SPACE);
        Thread.Sleep(1500);
        var playing = app.Find("currentTimeReadout").Name;
        app.Press(VirtualKeyShort.SPACE);

        Assert.NotEqual(before, playing);
    }

    [UiFact]
    public void Save_WritesADocumentThatReopensWithTheNewCue()
    {
        // Scenario: open a macOS document on Windows — "saving it writes a document macOS can open"
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        var path = MakeDocument(workDir);
        using var app = AppSession.Launch(path);
        app.Find("audioWaveform").Click();
        app.Press(VirtualKeyShort.KEY_M);
        Assert.True(app.WaitUntil(() => app.Find("documentTitle").Name.StartsWith("•", StringComparison.Ordinal)));

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);

        Assert.True(app.WaitUntil(() => !app.Find("documentTitle").Name.StartsWith("•", StringComparison.Ordinal)));
        var saved = CueListDocument.DecodeModel(File.ReadAllBytes(path));
        Assert.Single(saved.Items[0].Cues);
        Assert.Equal("OCUE"u8.ToArray(), File.ReadAllBytes(path)[..4]);
    }

    [UiFact]
    public void LyricMode_ShowsTheLyricsInspector()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "onlycue-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        using var app = AppSession.Launch(MakeDocument(workDir));
        app.Find("audioWaveform").Click();

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_2);

        Assert.NotNull(app.Find("pasteLyricsButton"));
        Assert.Contains("Lyric", app.Find("editorModeSubtitle").Name);
    }

    [UiFact]
    public void Settings_OpensWithItsTabs()
    {
        using var app = AppSession.Launch();
        app.Find("startNewProject").AsButton().Invoke();
        app.WaitUntil(() => app.TryFind("emptyPreview", TimeSpan.FromSeconds(1)) is not null);

        app.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_COMMA);

        var settings = app.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId("settingsWindow"));
        Assert.True(app.WaitUntil(() =>
            (settings ??= app.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId("settingsWindow"))) is not null));
    }
}
