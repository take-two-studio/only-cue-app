using System.Diagnostics;
using System.Text;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Services.Export;

namespace OnlyCue.Services.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/ExportFolderTests*.swift</c> (#907, #978): replacing an
/// exported folder must never cost the user their media. The folder being replaced often holds
/// the only copy of the files being exported, because a bundle opened on another computer plays
/// from its own <c>media/</c>.</summary>
public sealed class ExportFolderTests : IDisposable
{
    private readonly TempDirectory _temp = new("exportfolder");
    private readonly List<string> _links = [];

    public void Dispose()
    {
        // Links first: the cleanup must not go through them.
        foreach (var link in _links)
        {
            Directory.Delete(link);
        }

        foreach (var file in Directory.EnumerateFiles(_temp.Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        _temp.Dispose();
    }

    // MARK: - Fixtures

    private string Show => _temp.PathTo("Show");

    private string ShowCuelist => Path.Combine(Show, "Show.cuelist");

    private string InMedia(string name) => Path.Combine(Show, "media", name);

    private string Outside(string name, string? content = null) =>
        _temp.MakeFile(name, Encoding.UTF8.GetBytes(content ?? name));

    /// <summary>A bundle at <c>Show/</c> whose <c>media/</c> holds the only copy of each file,
    /// which contains its own name.</summary>
    private ProjectModel MakeBundle(params string[] files)
    {
        Directory.CreateDirectory(Path.Combine(Show, "media"));
        foreach (var name in files)
        {
            File.WriteAllText(InMedia(name), name);
        }

        File.WriteAllText(ShowCuelist, "old");
        var items = files.Select(name => new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = name, Kind = MediaKind.Video, Duration = 1, BookmarkData = [9] },
            Cues = []
        }).ToList();
        return new ProjectModel
        {
            SchemaVersion = ProjectModel.CurrentSchemaVersion,
            Id = Guid.NewGuid(),
            Name = "Show",
            CuePointTypes = [],
            Items = items,
            ActiveItemId = items.FirstOrDefault()?.Id
        };
    }

    private static BundleLayout Plan(string destination, params BundleLayout.Source[] sources) =>
        BundleWriter.Layout(sources, destination);

    /// <summary>An export that reads from the bundle's own <c>media/</c>, with the files in
    /// <paramref name="missing"/> not located.</summary>
    private BundleLayout Plan(ProjectModel model, params string[] missing) => Plan(Show, [.. model.Items.Select(item =>
        new BundleLayout.Source(item.Id, item.Media.DisplayName, missing.Contains(item.Media.DisplayName) ? null : InMedia(item.Media.DisplayName)))]);

    private static void Export(
        BundleLayout layout,
        ProjectModel model,
        string folder,
        string? documentPath = null,
        IReadOnlyList<string>? openDocuments = null,
        IReadOnlyList<string>? otherProjectsMedia = null,
        Action<string, string>? move = null) =>
        ExportFolder.Write(
            layout, folder, documentPath, openDocuments ?? [], path => BundleWriter.Write(layout, model, path),
            () => otherProjectsMedia ?? [], move: move);

    private static SortedDictionary<string, string> Contents(string folder) => new(
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllText),
        StringComparer.Ordinal);

    private string[] Siblings => [.. Directory.EnumerateFileSystemEntries(_temp.Root).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    private void AssertRefuses(
        BundleLayout layout, ProjectModel model, string? documentPath = null, IReadOnlyList<string>? openDocuments = null,
        IReadOnlyList<string>? otherProjectsMedia = null)
    {
        var before = Contents(Show);
        var siblings = Siblings;

        Assert.Throws<WouldLoseFilesException>(() => Export(layout, model, Show, documentPath, openDocuments, otherProjectsMedia));

        Assert.Equal(before, Contents(Show));
        Assert.Equal(siblings, Siblings);
    }

    private void LinkFolder(string link, string target)
    {
        _links.Add(link);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        // A junction needs no special rights, unlike a symbolic link.
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    // MARK: - New folders

    [Fact]
    public void ANewFolder_GetsTheExport_AndNothingElseStaysBehind()
    {
        var model = MakeBundle("1.mp4");

        Export(Plan(model), model, _temp.PathTo("New"));

        Assert.Equal(["New.cuelist", "media/1.mp4"], Contents(_temp.PathTo("New")).Keys);
        Assert.Equal(["New", "Show"], Siblings);
        Assert.False(new DirectoryInfo(_temp.PathTo("New")).Attributes.HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void ANewFolder_WhenACopyFails_IsNotCreated()
    {
        var model = MakeBundle("1.mp4");
        var layout = Plan(model);
        File.Delete(InMedia("1.mp4"));

        Assert.ThrowsAny<IOException>(() => Export(layout, model, _temp.PathTo("New")));

        Assert.Equal(["Show"], Siblings);
    }

    [Fact]
    public void ANewFolder_WithMissingMedia_GetsTheRest()
    {
        var model = MakeBundle("1.mp4", "2.mp4");

        Export(Plan(model, missing: "2.mp4"), model, _temp.PathTo("New"));

        Assert.Equal(["New.cuelist", "media/1.mp4"], Contents(_temp.PathTo("New")).Keys);
    }

    [Fact]
    public void AFileWithTheNameOfTheFolder_IsKept()
    {
        // Nobody was asked whether it may be replaced.
        var model = MakeBundle("1.mp4");
        var file = Outside("New");

        Assert.Throws<WouldLoseFilesException>(() => Export(Plan(model), model, file));

        Assert.Equal("New", File.ReadAllText(file));
    }

    // MARK: - Replacing

    [Fact]
    public void TheBundleThatHoldsTheMedia_KeepsEveryFile()
    {
        var model = MakeBundle("1.mp4", "2.mp4");

        Export(Plan(model), model, Show);

        var files = Contents(Show);
        Assert.Equal("1.mp4", files["media/1.mp4"]);
        Assert.Equal("2.mp4", files["media/2.mp4"]);
        var written = CueListDocument.DecodeModel(File.ReadAllBytes(ShowCuelist));
        Assert.Equal(["media/1.mp4", "media/2.mp4"], written.Items.Select(item => item.Media.BundlePath!));
        Assert.Equal(["Show"], Siblings);
    }

    [Fact]
    public void APotPlayerFolderThatHoldsTheVideos_KeepsEveryFile()
    {
        var model = MakeBundle("1.mp4");
        var video = Path.Combine(Show, "1.mp4");
        File.Move(InMedia("1.mp4"), video);
        File.Delete(ShowCuelist);
        var layout = PotPlayerBundleWriter.Layout([new(model.Items[0].Id, "1.mp4", video)], Show);

        ExportFolder.Write(layout, Show, null, [], path => PotPlayerBundleWriter.Write(layout, model, path));

        Assert.Equal("1.mp4", Contents(Show)["1.mp4"]);
    }

    [Fact]
    public void WhenTheProjectPlaysFromElsewhere_WhatTheOldFolderHeldIsDropped()
    {
        var model = MakeBundle("1.mp4");
        File.WriteAllText(InMedia("removed.mp4"), "stale");
        var layout = Plan(Show, new BundleLayout.Source(model.Items[0].Id, "1.mp4", Outside("1.mp4")));

        Export(layout, model, Show);

        Assert.Equal(["Show.cuelist", "media/1.mp4"], Contents(Show).Keys);
    }

    [Fact]
    public void WhenACopyFails_TheOldFolderIsUnchanged()
    {
        var model = MakeBundle("1.mp4", "2.mp4");
        var layout = Plan(model);
        File.Delete(InMedia("2.mp4"));
        var before = Contents(Show);

        Assert.ThrowsAny<IOException>(() => Export(layout, model, Show));

        Assert.Equal(before, Contents(Show));
        Assert.Equal(["Show"], Siblings);
    }

    [Theory]
    [InlineData("1.mp4", "2.mp4")]
    [InlineData("2.mp4")]
    public void WithMissingMedia_ItRefuses(params string[] missing)
    {
        // They may be the ones in the folder, so a "successful" export would delete them.
        var model = MakeBundle("1.mp4", "2.mp4");

        AssertRefuses(Plan(model, missing), model);
    }

    [Fact]
    public void AnEmptyProject_IsRefused()
    {
        var model = MakeBundle("1.mp4");
        model.Items = [];

        AssertRefuses(Plan(model), model);
    }

    // MARK: - Files still in use

    [Fact]
    public void AReorderedBundle_KeepsEachFileUnderItsName()
    {
        // The open project finds its media by path afterwards, so a clip must not end up
        // under a name that another clip had.
        var model = MakeBundle("Song.mp4", "Song-2.mp4", "Song-3.mp4");
        model.Items.Reverse();
        var layout = Plan(Show, [.. model.Items.Select(item => new BundleLayout.Source(item.Id, "Song.mp4", InMedia(item.Media.DisplayName)))]);

        Export(layout, model, Show);

        var files = Contents(Show);
        Assert.All(new[] { "Song.mp4", "Song-2.mp4", "Song-3.mp4" }, name => Assert.Equal(name, files["media/" + name]));
    }

    [Fact]
    public void WhenAFileWouldChangeItsName_ItRefuses()
    {
        var model = MakeBundle("Song-2.mp4");

        AssertRefuses(BundleLayout.Plan([new(model.Items[0].Id, "Song.mp4", InMedia("Song-2.mp4"))]), model);
    }

    [Fact]
    public void WhenMediaWouldMoveWithinTheFolder_ItRefuses()
    {
        var model = MakeBundle("1.mp4");
        var layout = Plan(model);
        var before = Contents(Show);

        Assert.Throws<WouldLoseFilesException>(() =>
            ExportFolder.Write(layout, Show, null, [], path => PotPlayerBundleWriter.Write(layout, model, path)));

        Assert.Equal(before, Contents(Show));
    }

    [Fact]
    public void TheOpenProjectsOwnBundle_IsReplaced()
    {
        var model = MakeBundle("1.mp4");

        Export(Plan(model), model, Show, ShowCuelist, [ShowCuelist]);

        Assert.NotEqual("old", Contents(Show)["Show.cuelist"]);
    }

    [Fact]
    public void WhenTheOpenProjectsFileWouldBeDeleted_ItRefuses()
    {
        var model = MakeBundle("1.mp4");
        var edit = Path.Combine(Show, "My Edit.cuelist");
        File.WriteAllText(edit, "edit");

        AssertRefuses(Plan(model), model, edit, [edit]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenAnotherOpenProjectIsSavedThere_ItRefuses(bool isSaved)
    {
        var model = MakeBundle("1.mp4");

        AssertRefuses(Plan(model), model, isSaved ? _temp.PathTo("Show.cuelist") : null, [ShowCuelist]);
    }

    [Fact]
    public void AReadOnlyFile_IsNotReplaced_AndCopiesCanBeDeleted()
    {
        var model = MakeBundle("1.mp4");
        File.SetAttributes(InMedia("1.mp4"), FileAttributes.ReadOnly);

        AssertRefuses(Plan(model), model);
        Export(Plan(model), model, _temp.PathTo("New"));

        Directory.Delete(_temp.PathTo("New"), recursive: true);
    }

    // MARK: - Links

    [Fact]
    public void MediaReachedThroughALink_IsCopiedOnce_AndKept()
    {
        var model = MakeBundle("1.mp4");
        model.Items.Add(new MediaItem { Id = Guid.NewGuid(), Media = model.Items[0].Media.DeepClone(), Cues = [] });
        LinkFolder(_temp.PathTo("Link"), Path.Combine(Show, "media"));
        var layout = Plan(Show,
            new BundleLayout.Source(model.Items[0].Id, "1.mp4", InMedia("1.mp4")),
            new BundleLayout.Source(model.Items[1].Id, "1.mp4", _temp.PathTo("Link", "1.mp4")));

        Export(layout, model, Show);

        Assert.Equal(["Show.cuelist", "media/1.mp4"], Contents(Show).Keys);
        Assert.Equal("1.mp4", Contents(Show)["media/1.mp4"]);
    }

    [Fact]
    public void ALinkToAFolder_StaysALink_AndTheFolderIsReplaced()
    {
        var model = MakeBundle("1.mp4");
        var real = _temp.PathTo("Real");
        Directory.Move(Show, real);
        LinkFolder(Show, real);

        Export(Plan(model), model, Show);

        Assert.Equal("1.mp4", Contents(real)["media/1.mp4"]);
        Assert.NotNull(new DirectoryInfo(Show).LinkTarget);
    }

    [Fact]
    public void ALinkInTheOldFolder_IsNotFollowed()
    {
        // Cleaning up must not reach files that only the link leads to.
        var model = MakeBundle("1.mp4");
        var kept = Path.Combine(_temp.PathTo("Elsewhere"), "kept.mp4");
        Directory.CreateDirectory(_temp.PathTo("Elsewhere"));
        File.WriteAllText(kept, "kept");
        LinkFolder(Path.Combine(Show, "more"), _temp.PathTo("Elsewhere"));
        _links.Clear(); // goes with the old folder
        Directory.CreateDirectory(_temp.PathTo("Target"));
        LinkFolder(_temp.PathTo("Elsewhere", "inner"), _temp.PathTo("Target"));
        var layout = Plan(Show, new BundleLayout.Source(model.Items[0].Id, "1.mp4", Outside("1.mp4")));

        Export(layout, model, Show);

        Assert.Equal("kept", File.ReadAllText(kept));
        Assert.True(Directory.Exists(_temp.PathTo("Elsewhere", "inner")));
        Assert.Equal(["Show.cuelist", "media/1.mp4"], Contents(Show).Keys);
        Assert.Equal(["1.mp4", "Elsewhere", "Show", "Target"], Siblings);
    }

    // MARK: - Removed clips

    [Fact]
    public void WhenARemovedClipsFileIsOnlyInTheFolder_ItRefuses()
    {
        // Undo can bring back a removed clip, but not its only file.
        var model = MakeBundle("1.mp4", "2.mp4");
        model.Items.RemoveAt(1);

        AssertRefuses(Plan(model), model);
    }

    [Fact]
    public void WhenARemovedClipsFileIsInTheProjectsOwnBundle_ItRefuses()
    {
        var model = MakeBundle("2.mp4");
        var layout = Plan(Show, new BundleLayout.Source(model.Items[0].Id, "1.mp4", Outside("1.mp4")));

        AssertRefuses(layout, model, ShowCuelist, [ShowCuelist]);
    }

    [Fact]
    public void WhenANewClipTakesARemovedClipsName_ItRefuses()
    {
        var model = MakeBundle("1.mp4", "2.mp4");
        var layout = Plan(Show,
            new BundleLayout.Source(model.Items[0].Id, "1.mp4", InMedia("1.mp4")),
            new BundleLayout.Source(model.Items[1].Id, "2.mp4", Outside("2.mp4", "other")));

        AssertRefuses(layout, model);
    }

    [Fact]
    public void WhenARemovedClipsFileHasATwin_ItRefuses()
    {
        // The remaining clip's file has the same content, but undo looks for the other one.
        var model = MakeBundle("1.mp4", "2.mp4");
        File.WriteAllText(InMedia("2.mp4"), "1.mp4");
        model.Items.RemoveAt(1);

        AssertRefuses(Plan(model), model);
    }

    [Fact]
    public void WhenTheFolderHoldsACopyOfTheClip_TheProjectsOwnBundleIsReplaced()
    {
        // The usual case on the computer that made the bundle.
        var model = MakeBundle("1.mp4");
        var layout = Plan(Show, new BundleLayout.Source(model.Items[0].Id, "1.mp4", Outside("1.mp4")));

        Export(layout, model, Show, ShowCuelist, [ShowCuelist]);

        Assert.NotEqual("old", Contents(Show)["Show.cuelist"]);
    }

    [Fact]
    public void WhenANewClipsNameDiffersOnlyInCase_ItRefuses()
    {
        var model = MakeBundle("Song.mp4");
        var layout = Plan(Show, new BundleLayout.Source(model.Items[0].Id, "song.mp4", Outside("song.mp4", "other")));

        AssertRefuses(layout, model, ShowCuelist, [ShowCuelist]);
    }

    [Fact]
    public void WhenCopiesInTheFolderChangeNames_TheProjectsOwnBundleIsReplaced()
    {
        // Clips that play from outside are named after the project, so their copies can trade
        // names or get new ones. No file is lost.
        var model = MakeBundle("Song.mp4", "Song-2.mp4", "3.mp4");
        var layout = Plan(Show,
            new BundleLayout.Source(model.Items[0].Id, "Song.mp4", Outside("Song-2.mp4")),
            new BundleLayout.Source(model.Items[1].Id, "Song.mp4", Outside("Song.mp4")),
            new BundleLayout.Source(model.Items[2].Id, "Intro.mp4", Outside("3.mp4")));

        Export(layout, model, Show, ShowCuelist, [ShowCuelist]);

        var files = Contents(Show);
        Assert.Equal("Song-2.mp4", files["media/Song.mp4"]);
        Assert.Equal("Song.mp4", files["media/Song-2.mp4"]);
        Assert.Equal("3.mp4", files["media/Intro.mp4"]);
    }

    [Fact]
    public void HiddenFilesInTheFolder_DoNotMatter()
    {
        var model = MakeBundle("1.mp4");
        File.WriteAllText(InMedia(".DS_Store"), "");
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(InMedia("desktop.ini"), "");
            File.SetAttributes(InMedia("desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        }

        Export(Plan(model), model, Show);

        Assert.Equal(["Show.cuelist", "media/1.mp4"], Contents(Show).Keys);
    }

    // MARK: - Other open projects

    /// <summary>A project with one clip that plays from outside <c>Show/</c>.</summary>
    private (ProjectModel Model, BundleLayout Layout) MakeProjectElsewhere()
    {
        var model = MakeBundle("1.mp4", "2.mp4");
        model.Items.RemoveAt(1);
        return (model, Plan(Show, new BundleLayout.Source(model.Items[0].Id, "song.mp4", Outside("song.mp4"))));
    }

    [Fact]
    public void WhenAnotherProjectPlaysFromTheFolder_ItRefuses()
    {
        var (model, layout) = MakeProjectElsewhere();

        AssertRefuses(layout, model, otherProjectsMedia: [InMedia("2.mp4")]);
    }

    [Fact]
    public void WhenAnotherProjectPlaysAFileThatIsKept_TheFolderIsReplaced()
    {
        var model = MakeBundle("1.mp4");

        Export(Plan(model), model, Show, otherProjectsMedia: [InMedia("1.mp4")]);

        Assert.Equal("1.mp4", Contents(Show)["media/1.mp4"]);
    }

    [Fact]
    public void WhenAnotherProjectPlaysFromElsewhere_TheFolderIsReplaced()
    {
        var (model, layout) = MakeProjectElsewhere();

        Export(layout, model, Show, otherProjectsMedia: [_temp.PathTo("song.mp4")]);

        Assert.Equal("song.mp4", Contents(Show)["media/song.mp4"]);
    }

    [Fact]
    public void WhereAnotherOpenProjectWasSaved_ItRefuses_AlsoThroughALink()
    {
        // The folder was deleted, for example by a colleague. The next save of that project
        // would silently overwrite the export.
        var (model, layout) = MakeProjectElsewhere();
        Directory.Delete(Show, recursive: true);
        LinkFolder(_temp.PathTo("Link"), _temp.Root);

        foreach (var folder in new[] { Show, _temp.PathTo("Link", "Show") })
        {
            Assert.Throws<WouldLoseFilesException>(() => Export(layout, model, folder, openDocuments: [ShowCuelist]));
            Assert.Throws<WouldLoseFilesException>(() =>
                Export(layout, model, folder, Path.Combine(Show, "b.cuelist"), [Path.Combine(Show, "b.cuelist"), ShowCuelist]));
        }

        Assert.False(Directory.Exists(Show));
    }

    [Fact]
    public void WhereTheProjectItselfWasSaved_ItExports()
    {
        var (model, layout) = MakeProjectElsewhere();
        Directory.Delete(Show, recursive: true);

        Export(layout, model, Show, ShowCuelist, [ShowCuelist]);

        Assert.Equal("song.mp4", Contents(Show)["media/song.mp4"]);
    }

    [Fact]
    public void ANewFolder_DoesNotLookForTheMediaOfOtherProjects()
    {
        // That can be slow.
        var (model, layout) = MakeProjectElsewhere();

        ExportFolder.Write(layout, _temp.PathTo("New"), null, [], path => BundleWriter.Write(layout, model, path),
            () => throw new InvalidOperationException("looked up"));

        Assert.True(Directory.Exists(_temp.PathTo("New")));
    }

    // MARK: - Interrupted replacements

    /// <summary><see cref="Show"/> as the export moves it: on macOS, the temporary folder is
    /// reached through a link.</summary>
    private string Target => ExportFolder.Resolve(Show);

    /// <summary>Moves like the system, except that a move for which
    /// <paramref name="failing"/> returns true fails.</summary>
    private static Action<string, string> MoveFailing(Func<string, string, bool> failing) => (from, to) =>
    {
        if (failing(from, to))
        {
            throw new IOException("failed");
        }

        Directory.Move(from, to);
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheReplacementFails_TheOldFolderIsUnchanged(bool atFirst)
    {
        var model = MakeBundle("1.mp4");
        var before = Contents(Show);

        Assert.Throws<IOException>(() => Export(Plan(model), model, Show, move: MoveFailing((from, to) =>
            atFirst ? from == Target : to == Target && !from.Contains("(previous)"))));

        Assert.Equal(before, Contents(Show));
        Assert.Equal(["Show"], Siblings);
    }

    [Fact]
    public void WhenTheOldFolderCannotBePutBack_ItIsKept_AndTheErrorSaysWhere()
    {
        var model = MakeBundle("1.mp4");
        var before = Contents(Show);

        var error = Assert.Throws<OldFolderMovedException>(() => Export(Plan(model), model, Show, move: MoveFailing((_, to) => to == Target)));

        Assert.Equal(Target + " (previous)", error.Location);
        Assert.Equal(before, Contents(error.Location));
        Assert.Equal(["Show (previous)"], Siblings);
    }

    [Fact]
    public void Meanwhile_TheOldFolderIsBesideTheNewOne()
    {
        // If the app is killed or the drive unplugged halfway, nothing can tell the user where
        // the old folder is, so it must be easy to find.
        var model = MakeBundle("1.mp4");
        var before = Contents(Show);
        Directory.CreateDirectory(_temp.PathTo("Show (previous)")); // left by an earlier interruption
        SortedDictionary<string, string>? found = null;

        Export(Plan(model), model, Show, move: (from, to) =>
        {
            if (to == Target)
            {
                found = Contents(_temp.PathTo("Show (previous 2)"));
            }

            Directory.Move(from, to);
        });

        Assert.Equal(before, found);
        Assert.Equal(["Show", "Show (previous)"], Siblings);
    }

    // MARK: - Open files

    [Fact]
    public void AFileThatIsOpen_IsReleasedFirst()
    {
        // Windows does not rename a folder while a file in it is open, such as the clip that is
        // loaded. A player gives it up a moment after it was told to.
        var model = MakeBundle("1.mp4");
        var layout = Plan(model);
        var open = File.Open(InMedia("1.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read);

        ExportFolder.Write(layout, Show, null, [], path => BundleWriter.Write(layout, model, path),
            releaseFiles: () => CloseSoon(open));

        Assert.NotEqual("old", Contents(Show)["Show.cuelist"]);
        Assert.Equal(["Show"], Siblings);
    }

    [Fact]
    public void AFileThatStaysOpen_LeavesTheOldFolderUnchanged()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // other systems rename it all the same
        }

        var model = MakeBundle("1.mp4");
        var before = Contents(Show);
        using (File.Open(InMedia("1.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => Export(Plan(model), model, Show));
        }

        Assert.Equal(before, Contents(Show));
        Assert.Equal(["Show"], Siblings);
    }

    /// <summary>On a thread of its own: the tests that run at the same time can keep the thread pool
    /// busy for longer than the export keeps trying (#1007).</summary>
    private static void CloseSoon(FileStream file) => new Thread(() =>
    {
        Thread.Sleep(300);
        file.Dispose();
    }).Start();

    [Theory]
    [InlineData("New")]
    [InlineData("Show")]
    public void ANewFileThatIsBusyForAMoment_DoesNotFailTheExport(string folder)
    {
        // A virus scanner or a sync client opens files that were just written.
        var model = MakeBundle("1.mp4");
        var layout = Plan(model);

        ExportFolder.Write(layout, _temp.PathTo(folder), null, [], path =>
        {
            BundleWriter.Write(layout, model, path);
            var busy = File.Open(Path.Combine(path, "media", "1.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read);
            CloseSoon(busy);
        });

        Assert.Equal("1.mp4", Contents(_temp.PathTo(folder))["media/1.mp4"]);
        Assert.Equal(folder == "New" ? ["New", "Show"] : ["Show"], Siblings);
    }

    [Fact]
    public void AFileThatNobodyClosed_IsReleased()
    {
        // Some Windows media objects cannot be closed, such as the one that makes a poster.
        var model = MakeBundle("1.mp4");
        Abandon(InMedia("1.mp4"));

        Export(Plan(model), model, Show);

        Assert.NotEqual("old", Contents(Show)["Show.cuelist"]);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Abandon(string file) => _ = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read).Length;

    [Fact]
    public void AnOldFileThatIsBusyForAMoment_IsCleanedUp()
    {
        var model = MakeBundle("1.mp4");

        Export(Plan(model), model, Show, move: (from, to) =>
        {
            Directory.Move(from, to);
            if (from.EndsWith("(previous)", StringComparison.Ordinal))
            {
                var busy = File.Open(Path.Combine(to, "media", "1.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read);
                CloseSoon(busy);
            }
        });

        Assert.Equal(["Show"], Siblings);
    }

    [Fact]
    public void AFolderWithTwoAddresses_IsRecognized()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Such as a mapped drive and its network path; `subst` makes one without a network.
        var (model, layout) = MakeProjectElsewhere();
        // A letter can be taken although nothing is there, such as an empty card reader.
        var drive = Enumerable.Range('G', 'Z' - 'G' + 1).Select(letter => $"{(char)letter}:").Except(Environment.GetLogicalDrives().Select(name => name[..2]))
            .First(letter => Subst($"{letter} \"{_temp.Root}\""));
        var isRemoved = false;
        try
        {
            AssertRefuses(layout, model, openDocuments: [drive + @"\Show\Show.cuelist"]);
            AssertRefuses(layout, model, otherProjectsMedia: [drive + @"\Show\media\2.mp4"]);
        }
        finally
        {
            isRemoved = Subst($"{drive} /d");
        }

        Assert.True(isRemoved);
    }

    private static bool Subst(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("subst.exe", arguments) { CreateNoWindow = true })!;
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    [Fact]
    public void FilesInAHiddenFolder_DoNotMatter()
    {
        // Sync clients and file servers leave some behind.
        var model = MakeBundle("1.mp4");
        Directory.CreateDirectory(InMedia(".AppleDouble"));
        File.WriteAllText(Path.Combine(InMedia(".AppleDouble"), "1.mp4"), "");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(InMedia("hidden"));
            File.WriteAllText(Path.Combine(InMedia("hidden"), "state"), "");
            File.SetAttributes(InMedia("hidden"), FileAttributes.Hidden | FileAttributes.Directory);
        }

        Export(Plan(model), model, Show);

        Assert.Equal(["Show.cuelist", "media/1.mp4"], Contents(Show).Keys);
    }
}
