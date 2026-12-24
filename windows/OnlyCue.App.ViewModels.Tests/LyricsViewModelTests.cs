using OnlyCue.App.ViewModels.Document;
using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>Lyric mode: paste, tap-along stamping (T), the unplaced/placed
/// split and the offset (macOS <c>LyricsInspectorPane</c> + <c>DocumentView</c>
/// stamp shortcut).</summary>
public sealed class LyricsViewModelTests
{
    private readonly FakePlaybackEngine _engine = new();

    private DocumentViewModel MakeVm()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), new InMemorySettingsStore()));
    }

    [Fact]
    public async Task Paste_AddsUnplacedLines()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();

        vm.Lyrics.Paste("first line\nsecond line\n\nthird");

        // Blank lines are kept: the inspector shows them as ♪ (instrumental) beats.
        Assert.Equal(["first line", "second line", "", "third"], vm.Lyrics.Unplaced.Select(line => line.Text));
        Assert.Empty(vm.Lyrics.Placed);
        Assert.Equal("4 lines", vm.Lyrics.LineCountText);
    }

    [Fact]
    public async Task Stamp_PlacesTheNextLineAtThePlayheadAndAdvances()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        vm.Lyrics.Paste("one\ntwo");
        vm.EditorMode = EditorModeKind.Lyric;

        _engine.CurrentTime = 4;
        vm.StampLyricAtPlayhead();
        _engine.CurrentTime = 9;
        vm.StampLyricAtPlayhead();

        Assert.Equal([("one", 4.0), ("two", 9.0)], vm.Lyrics.Placed.Select(line => (line.Text, line.Time)));
        Assert.Empty(vm.Lyrics.Unplaced);
        Assert.Equal(2, vm.Waveform.LyricMarkers.Count);

        vm.UndoCommand.Execute(null);
        Assert.Single(vm.Lyrics.Unplaced);
    }

    [Fact]
    public async Task Stamp_OutsideLyricMode_DoesNothing()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        vm.Lyrics.Paste("one");

        vm.StampLyricAtPlayhead();

        Assert.Single(vm.Lyrics.Unplaced);
    }

    [Fact]
    public async Task Unplace_Delete_Edit_AndOffset()
    {
        using var vm = MakeVm();
        await vm.ReloadActiveAsync();
        vm.Lyrics.Paste("one\ntwo");
        vm.EditorMode = EditorModeKind.Lyric;
        _engine.CurrentTime = 2;
        vm.StampLyricAtPlayhead();
        var placed = vm.Lyrics.Placed[0];

        vm.Lyrics.CommitText(placed.Id, "ONE");
        Assert.Equal("ONE", vm.Lyrics.Placed[0].Text);

        vm.Lyrics.Unplace(placed.Id);
        Assert.Empty(vm.Lyrics.Placed);
        Assert.Equal(2, vm.Lyrics.Unplaced.Count);

        vm.Lyrics.Delete(placed.Id);
        Assert.Single(vm.Lyrics.Unplaced);

        vm.Lyrics.SetOffset(0.5);
        Assert.Equal(0.5, vm.Model.ActiveItem!.Lyrics.OffsetSeconds);
    }
}
