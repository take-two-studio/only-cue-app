using OnlyCue.Core.AppModel;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.AppModel;

/// <summary>
/// Ports <c>OnlyCueTests/RecentProjectsModelTests.swift</c> and
/// <c>OnlyCueTests/FirstLaunchHintTrackerTests.swift</c>. macOS reads the
/// recents from <c>NSDocumentController</c>; Windows has no such list, so
/// <see cref="RecentProjectsStore"/> keeps it in the settings store (spec W4) —
/// those cases are Windows additions.
/// </summary>
public sealed class RecentProjectsModelTests : IDisposable
{
    private readonly List<string> _created = [];

    private string MakeTempFile(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid()}-{name}");
        File.WriteAllBytes(path, [0x00]);
        _created.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var path in _created)
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Recents_DerivesNameAndExistsAndPreservesOrder()
    {
        var first = MakeTempFile("alpha.cuelist");
        var second = MakeTempFile("beta.cuelist");

        var rows = RecentProjectsModel.Recents([first, second]);

        Assert.Equal([first, second], rows.Select(row => row.Path));
        Assert.Equal(Path.GetFileNameWithoutExtension(first), rows[0].Name);
        Assert.Equal(Path.GetDirectoryName(first), rows[0].Folder);
        Assert.True(rows[0].Exists);
        Assert.NotNull(rows[0].Date);
    }

    [Fact]
    public void Recents_MarksMissingFileAsNotExisting()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-such-dir-" + Guid.NewGuid(), "ghost.cuelist");

        var rows = RecentProjectsModel.Recents([missing]);

        Assert.Single(rows);
        Assert.False(rows[0].Exists);
        Assert.Null(rows[0].Date);
        Assert.Equal("ghost", rows[0].Name);
    }

    [Fact]
    public void Recents_EmptyInput_EmptyOutput()
    {
        Assert.Empty(RecentProjectsModel.Recents([]));
    }

    [Fact]
    public void Removing_DropsTargetKeepsOrder()
    {
        const string alpha = @"C:\x\a.cuelist";
        const string beta = @"C:\x\b.cuelist";
        const string gamma = @"C:\x\c.cuelist";

        Assert.Equal([alpha, gamma], RecentProjectsModel.Removing(beta, [alpha, beta, gamma]));
        Assert.Equal([beta, gamma], RecentProjectsModel.Removing(alpha, [alpha, beta, gamma]));
    }

    [Fact]
    public void Removing_IgnoresCase_AsTheWindowsFileSystemDoes()
    {
        Assert.Equal([@"C:\x\b.cuelist"], RecentProjectsModel.Removing(@"c:\X\A.CUELIST", [@"C:\x\a.cuelist", @"C:\x\b.cuelist"]));
    }

    // MARK: - RecentProjectsStore (Windows addition)

    [Fact]
    public void Store_NoteOpened_PutsThePathFirst_WithoutDuplicates()
    {
        var store = new RecentProjectsStore(new InMemorySettingsStore());
        store.NoteOpened(@"C:\a.cuelist");
        store.NoteOpened(@"C:\b.cuelist");
        store.NoteOpened(@"C:\A.cuelist");

        Assert.Equal([@"C:\A.cuelist", @"C:\b.cuelist"], store.Paths);
    }

    [Fact]
    public void Store_CapsTheList()
    {
        var store = new RecentProjectsStore(new InMemorySettingsStore());
        for (var index = 0; index < RecentProjectsStore.MaximumCount + 3; index++)
        {
            store.NoteOpened($@"C:\doc{index}.cuelist");
        }

        Assert.Equal(RecentProjectsStore.MaximumCount, store.Paths.Count);
        Assert.Equal($@"C:\doc{RecentProjectsStore.MaximumCount + 2}.cuelist", store.Paths[0]);
    }

    [Fact]
    public void Store_PersistsRemoveAndClear()
    {
        var settings = new InMemorySettingsStore();
        var store = new RecentProjectsStore(settings);
        store.NoteOpened(@"C:\a.cuelist");
        store.NoteOpened(@"C:\b.cuelist");
        store.Remove(@"C:\a.cuelist");

        Assert.Equal([@"C:\b.cuelist"], new RecentProjectsStore(settings).Paths);

        store.Clear();
        Assert.Empty(new RecentProjectsStore(settings).Paths);
    }

    [Fact]
    public void Store_CorruptData_ReadsAsEmpty()
    {
        var settings = new InMemorySettingsStore();
        settings.SetString(RecentProjectsStore.StorageKey, "{not a list");
        Assert.Empty(new RecentProjectsStore(settings).Paths);
    }

    [Fact]
    public void Store_Load_MapsThePathsToRows()
    {
        var existing = MakeTempFile("gamma.cuelist");
        var store = new RecentProjectsStore(new InMemorySettingsStore());
        store.NoteOpened(existing);

        var rows = store.Load();

        Assert.Single(rows);
        Assert.True(rows[0].Exists);
    }

    // MARK: - FirstLaunchHintTrackerTests

    [Fact]
    public void Tracker_StartsUnshown()
    {
        Assert.False(new FirstLaunchHintTracker().HasShownWaveformZoomHint);
    }

    [Fact]
    public void Tracker_MarkShown_FlipsFlag()
    {
        var tracker = new FirstLaunchHintTracker();
        tracker.MarkShown();
        Assert.True(tracker.HasShownWaveformZoomHint);
    }

    [Fact]
    public void Tracker_MarkShown_IsIdempotent()
    {
        var tracker = new FirstLaunchHintTracker();
        tracker.MarkShown();
        tracker.MarkShown();
        Assert.True(tracker.HasShownWaveformZoomHint);
    }

    [Fact]
    public void Tracker_ResetForTesting_ClearsTheFlag()
    {
        var tracker = new FirstLaunchHintTracker();
        tracker.MarkShown();
        tracker.ResetForTesting();
        Assert.False(tracker.HasShownWaveformZoomHint);
    }
}
