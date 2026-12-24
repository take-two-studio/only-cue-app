using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>OnlyCueTests/MediaImporterTests.swift</c>. AVFoundation probing
/// is behind <see cref="IMediaProbe"/>, so a fake stands in for the WAV
/// fixtures, and loading the transport is the caller's <c>loadActive</c>
/// callback rather than a <c>PlayerEngine</c>.
/// </summary>
/// <remarks>
/// Not ported as such: the assertions on <c>engine.duration</c> after a load
/// (they pin AVFoundation decoding a real WAV; the Windows probe and engine get
/// their own tests in <c>OnlyCue.Platform.Windows.Tests</c>). They are replaced
/// by assertions that <c>loadActive</c> runs exactly when Swift would load.
/// </remarks>
public sealed class MediaImporterTests
{
    private sealed class FakeProbe : IMediaProbe
    {
        public Dictionary<string, MediaProbeResult?> Results { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Throwing { get; } = new(StringComparer.Ordinal);

        public List<string> Probed { get; } = [];

        public Task<MediaProbeResult?> ProbeAsync(string path, CancellationToken cancellationToken = default)
        {
            lock (Probed)
            {
                Probed.Add(path);
            }

            if (Throwing.Contains(path))
            {
                throw new IOException("unreadable");
            }

            return Task.FromResult(Results.GetValueOrDefault(path));
        }

        public string Audio(string name, double duration)
        {
            var path = Path.Combine(Path.GetTempPath(), "fixtures", name);
            Results[path] = new MediaProbeResult(MediaKind.Audio, duration, name);
            return path;
        }
    }

    private sealed class LoadSpy
    {
        public int Calls { get; private set; }

        public Task Load()
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    // MARK: - mediaKind(for:)

    [Fact]
    public void MediaKind_AudioExtension_ReturnsAudio() => Assert.Equal(MediaKind.Audio, MediaImporter.MediaKindFor("/tmp/song.mp3"));

    [Fact]
    public void MediaKind_VideoExtension_ReturnsVideo() => Assert.Equal(MediaKind.Video, MediaImporter.MediaKindFor("/tmp/clip.mp4"));

    [Fact]
    public void MediaKind_UnsupportedExtension_ReturnsNull() => Assert.Null(MediaImporter.MediaKindFor("/tmp/doc.pdf"));

    [Theory]
    [InlineData(@"C:\Show\Song.WAV", MediaKind.Audio)]
    [InlineData("a.m4a", MediaKind.Audio)]
    [InlineData("a.aiff", MediaKind.Audio)]
    [InlineData("a.flac", MediaKind.Audio)]
    [InlineData("a.wma", MediaKind.Audio)]
    [InlineData("a.mov", MediaKind.Video)]
    [InlineData("a.m4v", MediaKind.Video)]
    [InlineData("a.wmv", MediaKind.Video)]
    public void MediaKind_CoversTheCommonFormats(string path, MediaKind expected) =>
        Assert.Equal(expected, MediaImporter.MediaKindFor(path));

    [Fact]
    public void MediaKind_NoExtension_ReturnsNull() => Assert.Null(MediaImporter.MediaKindFor("/tmp/README"));

    // MARK: - importMedia

    [Fact]
    public async Task ImportMedia_SingleFile_AppendsItemAndLoadsIt()
    {
        var probe = new FakeProbe();
        var path = probe.Audio("song.wav", 2.0);
        var document = CueListDocument.CreateNew();
        var load = new LoadSpy();

        await MediaImporter.ImportMedia([path], document, probe, load.Load);

        var item = Assert.Single(document.Model.Items);
        Assert.Equal(item.Id, document.Model.ActiveItemId);
        Assert.Equal(MediaKind.Audio, item.Media.Kind);
        Assert.Equal("song.wav", item.Media.DisplayName);
        Assert.Equal(2.0, item.Media.Duration, 1);
        Assert.Equal(path, WindowsMediaPath.Decode(item.Media.BookmarkData));
        Assert.Empty(item.Cues);
        Assert.Equal(1, load.Calls);
    }

    [Fact]
    public async Task ImportMedia_MultipleFiles_AppendsAllInOrder()
    {
        var probe = new FakeProbe();
        var path1 = probe.Audio("one.wav", 1);
        var path2 = probe.Audio("two.wav", 2);
        var document = CueListDocument.CreateNew();

        await MediaImporter.ImportMedia([path1, path2], document, probe);

        Assert.Equal(["one.wav", "two.wav"], document.Model.Items.Select(item => item.Media.DisplayName));
        Assert.Equal(document.Model.Items[0].Id, document.Model.ActiveItemId);
    }

    [Fact]
    public async Task ImportMedia_PreservesOrder_WhenProbesFinishOutOfOrder()
    {
        var probe = new SlowFirstProbe();
        var document = CueListDocument.CreateNew();

        await MediaImporter.ImportMedia(["a.wav", "b.wav", "c.wav"], document, probe);

        Assert.Equal(["a.wav", "b.wav", "c.wav"], document.Model.Items.Select(item => item.Media.DisplayName));
    }

    [Fact]
    public async Task ImportMedia_PartialFailure_ImportsValid_AndReportsBatchError()
    {
        var probe = new FakeProbe();
        var valid = probe.Audio("valid.wav", 1);
        var unsupported = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        var document = CueListDocument.CreateNew();

        var error = await Assert.ThrowsAsync<MediaImportException>(() => MediaImporter.ImportMedia([valid, unsupported], document, probe));

        Assert.Equal(MediaImportErrorKind.Batch, error.Kind);
        Assert.Equal([Path.GetFileName(unsupported)], error.Unsupported);
        Assert.Single(document.Model.Items);
    }

    [Fact]
    public async Task ImportMedia_IntoNonEmptyDocument_PreservesPriorActive()
    {
        var probe = new FakeProbe();
        var path1 = probe.Audio("one.wav", 1);
        var path2 = probe.Audio("two.wav", 2);
        var document = CueListDocument.CreateNew();
        var load = new LoadSpy();
        await MediaImporter.ImportMedia([path1], document, probe, load.Load);
        var firstId = document.Model.ActiveItemId;

        await MediaImporter.ImportMedia([path2], document, probe, load.Load);

        Assert.Equal(2, document.Model.Items.Count);
        Assert.Equal(firstId, document.Model.ActiveItemId);
        Assert.Equal(1, load.Calls);
    }

    [Fact]
    public async Task ImportMedia_UnsupportedSingleFile_ThrowsBatchError()
    {
        var document = CueListDocument.CreateNew();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.pdf");
        var probe = new FakeProbe();

        var error = await Assert.ThrowsAsync<MediaImportException>(() => MediaImporter.ImportMedia([path], document, probe));

        Assert.Equal([Path.GetFileName(path)], error.Unsupported);
        Assert.Empty(document.Model.Items);
        Assert.Empty(probe.Probed);
    }

    [Fact]
    public async Task ImportMedia_ProbeRejectsOrThrows_CountsAsUnsupported()
    {
        var probe = new FakeProbe();
        var corrupt = Path.Combine(Path.GetTempPath(), "corrupt.wav");
        var unreadable = Path.Combine(Path.GetTempPath(), "unreadable.mp3");
        probe.Results[corrupt] = null;
        probe.Throwing.Add(unreadable);
        var document = CueListDocument.CreateNew();

        var error = await Assert.ThrowsAsync<MediaImportException>(() => MediaImporter.ImportMedia([corrupt, unreadable], document, probe));

        Assert.Equal(["corrupt.wav", "unreadable.mp3"], error.Unsupported);
        Assert.Empty(document.Model.Items);
    }

    [Fact]
    public async Task ImportMedia_IsOneUndoStep()
    {
        var probe = new FakeProbe();
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        await MediaImporter.ImportMedia([probe.Audio("a.wav", 1), probe.Audio("b.wav", 1)], document, probe, undoManager: undo);
        undo.Undo();

        Assert.Empty(document.Model.Items);
    }

    [Fact]
    public async Task ImportMedia_FallsBackToTheFileName_WhenTheProbeGivesNoName()
    {
        var probe = new FakeProbe();
        var path = Path.Combine(Path.GetTempPath(), "named.wav");
        probe.Results[path] = new MediaProbeResult(MediaKind.Audio, 3, "");
        var document = CueListDocument.CreateNew();

        await MediaImporter.ImportMedia([path], document, probe);

        Assert.Equal("named.wav", document.Model.Items[0].Media.DisplayName);
    }

    // MARK: - loadActive → ResolveActivePath

    [Fact]
    public void ResolveActivePath_ResolvesTheWindowsPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "fixtures", "song.wav");
        var item = Item(name: "song.wav", bookmark: WindowsMediaPath.Encode(path));
        var document = DocumentWith(item);

        Assert.Equal(path, MediaImporter.ResolveActivePath(document, null, candidate => candidate == path));
    }

    [Fact]
    public void ResolveActivePath_MissingFile_IsNull_AndPreservesTheItem()
    {
        var path = Path.Combine(Path.GetTempPath(), "fixtures", "gone.wav");
        var document = DocumentWith(Item(name: "gone.wav", bookmark: WindowsMediaPath.Encode(path)));

        Assert.Null(MediaImporter.ResolveActivePath(document, null, _ => false));
        Assert.Single(document.Model.Items);
    }

    [Fact]
    public void ResolveActivePath_NoActive_IsNull()
    {
        Assert.Null(MediaImporter.ResolveActivePath(CueListDocument.CreateNew(), null, _ => true));
    }

    [Fact]
    public void ResolveActivePath_MacItem_FindsItNextToTheDocument_WithoutRewritingTheBookmark()
    {
        var bookmark = MacBookmarkFixtureAlias.Build("Users", "someone", "act1.wav");
        var document = DocumentWith(Item(name: "act1.wav", bookmark: bookmark));
        var docDir = Path.Combine(Path.GetTempPath(), "Show");
        var expected = Path.Combine(docDir, "act1.wav");

        Assert.Equal(expected, MediaImporter.ResolveActivePath(document, docDir, candidate => candidate == expected));
        Assert.Equal(bookmark, document.Model.Items[0].Media.BookmarkData);
    }

    // MARK: - relinkMedia (#577)

    [Fact]
    public async Task RelinkMedia_RepointsTheItem_ClearsRememberedLtc_AndReloadsWhenActive()
    {
        var probe = new FakeProbe();
        var newPath = probe.Audio("new.wav", 90);
        var item = Item(name: "old.wav", cues: [Cue(5)]);
        item.RememberedLtc = new StripedTimecodeTrack { LtcChannel = 1 };
        var document = DocumentWith(item);
        var undo = new UndoManager();
        var load = new LoadSpy();

        await MediaImporter.RelinkMedia(newPath, item.Id, document, probe, load.Load, undo);

        var relinked = document.Model.Items[0];
        Assert.Equal(item.Id, relinked.Id);
        Assert.Single(relinked.Cues);
        Assert.Equal("new.wav", relinked.Media.DisplayName);
        Assert.Equal(90, relinked.Media.Duration);
        Assert.Equal(newPath, WindowsMediaPath.Decode(relinked.Media.BookmarkData));
        Assert.Null(relinked.RememberedLtc);
        Assert.Equal(1, load.Calls);
        Assert.Equal("Relink Media", undo.UndoActionName);
    }

    [Fact]
    public async Task RelinkMedia_InactiveItem_DoesNotReload()
    {
        var probe = new FakeProbe();
        var newPath = probe.Audio("new.wav", 90);
        MediaItem active = Item(name: "a.wav"), other = Item(name: "b.wav");
        var document = DocumentWith(active, other);
        var load = new LoadSpy();

        await MediaImporter.RelinkMedia(newPath, other.Id, document, probe, load.Load);

        Assert.Equal("new.wav", document.Model.Items[1].Media.DisplayName);
        Assert.Equal(0, load.Calls);
    }

    [Fact]
    public async Task RelinkMedia_UnsupportedSelection_Throws_AndChangesNothing()
    {
        var item = Item(name: "old.wav");
        var document = DocumentWith(item);

        var error = await Assert.ThrowsAsync<MediaImportException>(() =>
            MediaImporter.RelinkMedia(Path.Combine(Path.GetTempPath(), "notes.pdf"), item.Id, document, new FakeProbe()));

        Assert.Equal(MediaImportErrorKind.UnsupportedType, error.Kind);
        Assert.Equal("notes.pdf", error.Filename);
        Assert.Equal("old.wav", document.Model.Items[0].Media.DisplayName);
    }

    private sealed class SlowFirstProbe : IMediaProbe
    {
        public async Task<MediaProbeResult?> ProbeAsync(string path, CancellationToken cancellationToken = default)
        {
            if (path == "a.wav")
            {
                await Task.Delay(50, cancellationToken);
            }

            return new MediaProbeResult(MediaKind.Audio, 1, path);
        }
    }
}

/// <summary>The bookmark fixture lives in the Document tests' namespace.</summary>
internal static class MacBookmarkFixtureAlias
{
    public static byte[] Build(params string[] components) => Document.MacBookmarkFixture.Build(components);
}
