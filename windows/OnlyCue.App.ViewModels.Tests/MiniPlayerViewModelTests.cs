using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.MiniPlayer;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// The Mini Player's view model (P11–P13): the progress bar with cue markers
/// and its scrub, song / cue navigation, and the playback keys it takes while it
/// is the active window. Mirrors Swift <c>MiniPlayerHostView</c>,
/// <c>MiniPlaybackActions</c> and <c>DocumentView+MiniKeyMonitor</c>.
/// </summary>
public sealed class MiniPlayerViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "onlycue-mini-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakePlaybackEngine _engine = new();
    private readonly ManualTimerFactory _timers = new();
    private readonly KeymapStore _keymap = new(new InMemorySettingsStore());

    public MiniPlayerViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DocumentViewModel MakeDocument(params string[] names)
    {
        var document = CueListDocument.CreateNew();
        foreach (var name in names)
        {
            document.Model.Items.Add(new MediaItem
            {
                Id = Guid.NewGuid(),
                Media = new MediaReference { DisplayName = name, Kind = MediaKind.Audio, Duration = 120 }
            });
        }

        document.Model.ActiveItemId = document.Model.Items.FirstOrDefault()?.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), _timers, _engine,
            new FakeMediaPathResolver(_dir), new FakeWaveformProvider(), new InMemorySettingsStore()));
    }

    private static Cue AddCue(DocumentViewModel document, double time, int typeIndex = 0, string name = "")
    {
        var cue = new Cue { Id = Guid.NewGuid(), Time = time, TypeId = document.Model.CuePointTypes[typeIndex].Id, Name = name };
        document.Model.ActiveItem!.Cues.Add(cue);
        document.Model.ActiveItem.Cues.Sort((a, b) => a.Time.CompareTo(b.Time));
        return cue;
    }

    private async Task<(DocumentViewModel Document, MiniPlayerViewModel Mini)> AttachedAsync(params string[] names)
    {
        var document = MakeDocument(names.Length == 0 ? ["song.wav"] : names);
        await document.ReloadActiveAsync();
        var mini = new MiniPlayerViewModel(_keymap);
        mini.Attach(document);
        return (document, mini);
    }

    // MARK: - Detached / empty

    [Fact]
    public void Detached_IsEmptyAndInert()
    {
        using var mini = new MiniPlayerViewModel(_keymap);

        Assert.True(mini.IsEmpty);
        Assert.Equal(MiniPlayerModel.EmptyMediaName, mini.MediaName);
        Assert.Equal(0, mini.Progress);
        Assert.Empty(mini.Markers);
        Assert.False(mini.CanPreviousSong);
        Assert.False(mini.CanNextSong);
        Assert.False(mini.CanPreviousCue);
        Assert.False(mini.CanNextCue);
        Assert.False(mini.HandleKey(new KeyChord("space")));
    }

    [Fact]
    public void ADocumentWithoutMedia_ShowsTheEmptyStateAndIgnoresScrubs()
    {
        using var document = MakeDocument();
        using var mini = new MiniPlayerViewModel(_keymap);
        mini.Attach(document);

        Assert.True(mini.IsEmpty);
        mini.SeekToFraction(0.5);

        Assert.DoesNotContain(_engine.Log, entry => entry.StartsWith("seek", StringComparison.Ordinal));
    }

    // MARK: - Readouts and progress bar (P11)

    [Fact]
    public async Task Attached_MirrorsTheActiveClip()
    {
        var (document, mini) = await AttachedAsync("song.wav");
        using var _ = document;
        using var __ = mini;
        _engine.CurrentTime = 30;
        _timers.TickAll();

        Assert.False(mini.IsEmpty);
        Assert.Equal("song.wav", mini.MediaName);
        Assert.Equal(0.25, mini.Progress, 6);
        Assert.Equal("02:00", mini.LengthText);
        Assert.Equal(document.Transport.CurrentTimecode, mini.Clock);
        Assert.False(string.IsNullOrEmpty(mini.FramerateLabel));
    }

    [Fact]
    public async Task Markers_AreTheVisibleCuesAsFractionsInTheirTypeColours()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 60, typeIndex: 1);
        AddCue(document, 30, typeIndex: 0);
        document.Model.CuePointTypes[2].IsVisible = false;
        AddCue(document, 90, typeIndex: 2);
        _timers.TickAll();

        Assert.Collection(mini.Markers,
            first =>
            {
                Assert.Equal(0.25, first.Fraction, 6);
                Assert.Equal(document.Model.CuePointTypes[0].ColorHex, first.ColorHex);
            },
            second =>
            {
                Assert.Equal(0.5, second.Fraction, 6);
                Assert.Equal(document.Model.CuePointTypes[1].ColorHex, second.ColorHex);
            });
    }

    [Fact]
    public async Task Ticks_RaiseChangedOnlyWhenSomethingMoved()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        var changes = 0;
        mini.Changed += (_, _) => changes++;

        _timers.TickAll();
        Assert.Equal(0, changes);

        _engine.CurrentTime = 12;
        _timers.TickAll();
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task SeekToFraction_SeeksIntoTheClipClamped()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;

        mini.SeekToFraction(0.5);
        Assert.Equal(60, _engine.CurrentTime);
        Assert.Equal(0.5, mini.Progress, 6);

        mini.SeekToFraction(1.7);
        Assert.Equal(120, _engine.CurrentTime);

        mini.SeekToFraction(-0.2);
        Assert.Equal(0, _engine.CurrentTime);
    }

    [Fact]
    public async Task SeekToFraction_IsANoOpWhileTheLengthIsUnknown()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        _engine.Duration = 0;
        _engine.Log.Clear();

        mini.SeekToFraction(0.5);

        Assert.Empty(_engine.Log);
    }

    // MARK: - Song and cue navigation (P12)

    [Fact]
    public async Task SongButtons_AreDisabledAtTheListEdges()
    {
        var (document, mini) = await AttachedAsync("a.wav", "b.wav");
        using var _ = document;
        using var __ = mini;

        Assert.False(mini.CanPreviousSong);
        Assert.True(mini.CanNextSong);

        await mini.NextSongAsync();

        Assert.Equal("b.wav", mini.MediaName);
        Assert.True(mini.CanPreviousSong);
        Assert.False(mini.CanNextSong);
    }

    [Fact]
    public async Task SongButtons_SwitchTheItemAndPlay()
    {
        var (document, mini) = await AttachedAsync("a.wav", "b.wav");
        using var _ = document;
        using var __ = mini;

        await mini.NextSongAsync();

        Assert.Equal(document.Model.Items[1].Id, document.Model.ActiveItemId);
        Assert.Equal(Path.Combine(_dir, "b.wav"), _engine.LoadedPath);
        Assert.True(_engine.IsPlaying);

        await mini.PreviousSongAsync();
        Assert.Equal(document.Model.Items[0].Id, document.Model.ActiveItemId);
    }

    [Fact]
    public async Task CueButtons_StepBetweenCuesAndDisableAtTheEnds()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 10);
        AddCue(document, 20);
        _timers.TickAll();

        Assert.False(mini.CanPreviousCue);
        Assert.True(mini.CanNextCue);

        await mini.NextCueAsync();
        Assert.Equal(10, _engine.CurrentTime);
        await mini.NextCueAsync();
        Assert.Equal(20, _engine.CurrentTime);
        Assert.False(mini.CanNextCue);
        Assert.True(mini.CanPreviousCue);

        await mini.PreviousCueAsync();
        Assert.Equal(10, _engine.CurrentTime);
    }

    [Fact]
    public async Task PlayPause_TogglesTheEngine()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;

        mini.PlayPause();
        Assert.True(_engine.IsPlaying);
        Assert.True(mini.IsPlaying);

        mini.PlayPause();
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public async Task Go_SeeksToTheNextCueAndPlays()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 15);

        await mini.GoAsync();

        Assert.Equal(15, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task ShowsGo_FollowsShowMode()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        Assert.False(mini.IsShowMode);

        document.EditorMode = EditorModeKind.Show;

        Assert.True(mini.IsShowMode);
    }

    [Fact]
    public async Task CurrentAndNextCue_FollowThePlayhead()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 10, name: "Intro");
        AddCue(document, 40, name: "Verse");
        _engine.CurrentTime = 12;
        _timers.TickAll();

        Assert.Equal("Intro", mini.CurrentCue?.Name);
        Assert.Equal("Verse", mini.NextCue?.Cue.Name);
    }

    // MARK: - Playback keys while the Mini Player is active (P13)

    [Fact]
    public async Task HandleKey_DrivesTheDefaultPlaybackKeys()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 30);
        _engine.CurrentTime = 10;

        Assert.True(mini.HandleKey(new KeyChord("space")));
        Assert.True(_engine.IsPlaying);

        Assert.True(mini.HandleKey(new KeyChord("leftArrow")));
        Assert.Equal(9, _engine.CurrentTime);
        Assert.True(mini.HandleKey(new KeyChord("rightArrow")));
        Assert.Equal(10, _engine.CurrentTime);

        Assert.True(mini.HandleKey(new KeyChord("downArrow")));
        Assert.Equal(30, _engine.CurrentTime);
        Assert.True(mini.HandleKey(new KeyChord("upArrow")));
        Assert.Equal(30, _engine.CurrentTime); // no earlier cue

        Assert.True(mini.HandleKey(new KeyChord("]")));
        Assert.Equal(1.1, _engine.Rate, 6);
        Assert.True(mini.HandleKey(new KeyChord("[")));
        Assert.Equal(1.0, _engine.Rate, 6);
        Assert.True(mini.HandleKey(new KeyChord("]")));
        Assert.True(mini.HandleKey(new KeyChord("\\")));
        Assert.Equal(1.0, _engine.Rate, 6);
    }

    [Fact]
    public async Task HandleKey_ReturnIsGo()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        AddCue(document, 25);

        Assert.True(mini.HandleKey(new KeyChord("return")));

        Assert.Equal(25, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task HandleKey_RefusesEditingKeys()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;

        Assert.False(mini.HandleKey(new KeyChord("m")));
        Assert.False(mini.HandleKey(new KeyChord("1")));
        Assert.False(mini.HandleKey(new KeyChord("s")));
        Assert.False(mini.HandleKey(new KeyChord("z", KeyModifiers.Command)));

        Assert.Empty(document.Model.ActiveItem!.Cues);
    }

    [Fact]
    public async Task HandleKey_HonoursCustomBindings()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        _keymap.Rebind(KeymapAction.PlayPause, new KeyChord("p"));

        Assert.False(mini.HandleKey(new KeyChord("space")));
        Assert.True(mini.HandleKey(new KeyChord("p")));
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public async Task Detach_StopsFollowingTheDocument()
    {
        var (document, mini) = await AttachedAsync();
        using var _ = document;
        using var __ = mini;
        var changes = 0;
        mini.Changed += (_, _) => changes++;

        mini.Attach(null);
        changes = 0;
        _engine.CurrentTime = 50;
        _timers.TickAll();

        Assert.Equal(0, changes);
        Assert.True(mini.IsEmpty);
        Assert.Null(mini.Document);
    }
}
