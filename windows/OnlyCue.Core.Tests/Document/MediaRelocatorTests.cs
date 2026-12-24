using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/MediaRelocatorTests.swift</c>, adapted to spec W3's
/// Windows resolution order: <c>bundlePath</c> next to the document → the
/// Windows path blob → the file name (from the Mac bookmark's cached path) next
/// to the document → the same name in the document's <c>Media/</c> folder.
/// </summary>
public sealed class MediaRelocatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"relocator-{Guid.NewGuid()}");

    public MediaRelocatorTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private string MakeTempFile(string? name = null)
    {
        var path = Path.Combine(_tempDir, name ?? $"relocator-{Guid.NewGuid()}.wav");
        File.WriteAllBytes(path, [0x00, 0x01]);
        return path;
    }

    private static readonly string DocDir = Path.Combine(Path.GetTempPath(), "Shows", "My Show");

    private static Func<string, bool> Exists(params string[] paths)
    {
        var set = paths.ToHashSet(StringComparer.Ordinal);
        return set.Contains;
    }

    // MARK: - cachedPath

    [Fact]
    public void CachedPath_ReadsTheWindowsPathBlob()
    {
        var file = MakeTempFile();
        Assert.Equal(file, MediaRelocator.CachedPath(WindowsMediaPath.Encode(file)));
    }

    [Fact]
    public void CachedPath_ReadsTheMacBookmarksPath()
    {
        var bookmark = MacBookmarkFixture.Build("Users", "someone", "act1.wav");
        Assert.Equal("act1.wav", MediaRelocator.FileName(MediaRelocator.CachedPath(bookmark)!));
    }

    [Fact]
    public void CachedPath_NullForGarbageData() => Assert.Null(MediaRelocator.CachedPath([0x00, 0x01, 0x02]));

    // MARK: - candidates

    [Fact]
    public void CandidatePaths_IncludeTheStillExistingFile()
    {
        var file = MakeTempFile();

        var candidates = MediaRelocator.CandidatePaths(WindowsMediaPath.Encode(file), Path.GetFileName(file));

        Assert.Contains(file, candidates);
        Assert.Equal(file, MediaRelocator.FirstExisting(candidates));
    }

    [Fact]
    public void FirstExisting_PicksTheExistingPath()
    {
        var file = MakeTempFile();
        var missing = Path.Combine(_tempDir, $"missing-{Guid.NewGuid()}.wav");

        Assert.Equal(file, MediaRelocator.FirstExisting([missing, file]));
    }

    [Fact]
    public void FirstExisting_NullWhenNoneExist()
    {
        Assert.Null(MediaRelocator.FirstExisting([Path.Combine(_tempDir, "no", "a.wav"), Path.Combine(_tempDir, "no", "b.wav")]));
    }

    [Fact]
    public void CandidatePaths_BundlePathCandidateComesFirst()
    {
        var bookmark = WindowsMediaPath.Encode(MakeTempFile());

        var candidates = MediaRelocator.CandidatePaths(bookmark, "clip.wav", "media/clip.wav", DocDir);

        Assert.Equal(Path.Combine(DocDir, "media", "clip.wav"), candidates[0]);
    }

    [Fact]
    public void CandidatePaths_IgnoresBundlePath_WithoutDocumentDirectory()
    {
        var bookmark = WindowsMediaPath.Encode(MakeTempFile());

        var candidates = MediaRelocator.CandidatePaths(bookmark, "clip.wav", "media/clip.wav", null);

        Assert.DoesNotContain(candidates, path => path.EndsWith(Path.Combine("media", "clip.wav"), StringComparison.Ordinal));
    }

    [Fact]
    public void CandidatePaths_FollowTheW3Order_ForAMacBookmark()
    {
        var bookmark = MacBookmarkFixture.Build("Users", "someone", "Music", "act1.wav");

        var candidates = MediaRelocator.CandidatePaths(bookmark, "act1.wav", "media/act1.wav", DocDir);

        Assert.Equal(
            [
                Path.Combine(DocDir, "media", "act1.wav"),
                Path.Combine(DocDir, "act1.wav"),
                Path.Combine(DocDir, "Media", "act1.wav")
            ],
            candidates);
    }

    [Fact]
    public void CandidatePaths_ForAMacBookmark_NeverIncludeThePosixPathItself()
    {
        // The Mac's absolute path means nothing on Windows; only its file name is used.
        var bookmark = MacBookmarkFixture.Build("Users", "someone", "act1.wav");

        var candidates = MediaRelocator.CandidatePaths(bookmark, "act1.wav", null, DocDir);

        Assert.DoesNotContain("/Users/someone/act1.wav", candidates);
    }

    [Fact]
    public void CandidatePaths_WindowsBlob_ComesBeforeTheFileNameFallbacks()
    {
        var original = Path.Combine(_tempDir, "Media", "song.wav");

        var candidates = MediaRelocator.CandidatePaths(WindowsMediaPath.Encode(original), "song.wav", null, DocDir);

        Assert.Equal(original, candidates[0]);
        Assert.Equal(Path.Combine(DocDir, "song.wav"), candidates[1]);
        Assert.Equal(Path.Combine(DocDir, "Media", "song.wav"), candidates[2]);
    }

    [Fact]
    public void CandidatePaths_AddTheDisplayName_WhenItDiffersFromTheCachedFileName()
    {
        var bookmark = MacBookmarkFixture.Build("Users", "old-name.wav");

        var candidates = MediaRelocator.CandidatePaths(bookmark, "new-name.wav", null, DocDir);

        Assert.Equal(
            [
                Path.Combine(DocDir, "old-name.wav"),
                Path.Combine(DocDir, "new-name.wav"),
                Path.Combine(DocDir, "Media", "old-name.wav"),
                Path.Combine(DocDir, "Media", "new-name.wav")
            ],
            candidates);
    }

    [Fact]
    public void CandidatePaths_UnreadableBookmark_FallsBackToTheDisplayName()
    {
        var candidates = MediaRelocator.CandidatePaths([0x01, 0x02], "song.wav", null, DocDir);

        Assert.Equal([Path.Combine(DocDir, "song.wav"), Path.Combine(DocDir, "Media", "song.wav")], candidates);
    }

    [Fact]
    public void CandidatePaths_AreDeduplicated()
    {
        var original = Path.Combine(DocDir, "song.wav");

        var candidates = MediaRelocator.CandidatePaths(WindowsMediaPath.Encode(original), "song.wav", null, DocDir);

        Assert.Equal(candidates.Distinct().Count(), candidates.Count);
        Assert.Equal(original, candidates[0]);
    }

    // MARK: - resolve

    private static MediaReference Media(byte[] bookmark, string displayName = "act1.wav", string? bundlePath = null) =>
        new() { DisplayName = displayName, BookmarkData = bookmark, BundlePath = bundlePath };

    [Fact]
    public void Resolve_PrefersTheBundleCopy()
    {
        var bundle = Path.Combine(DocDir, "media", "act1.wav");
        var original = Path.Combine(_tempDir, "act1.wav");
        var media = Media(WindowsMediaPath.Encode(original), bundlePath: "media/act1.wav");

        Assert.Equal(bundle, MediaRelocator.Resolve(media, DocDir, Exists(bundle, original)));
    }

    [Fact]
    public void Resolve_UsesTheWindowsPath_WhenItExists()
    {
        var original = Path.Combine(_tempDir, "act1.wav");
        var media = Media(WindowsMediaPath.Encode(original));

        Assert.Equal(original, MediaRelocator.Resolve(media, DocDir, Exists(original, Path.Combine(DocDir, "act1.wav"))));
    }

    [Fact]
    public void Resolve_MacBookmark_FindsTheFileNextToTheDocument_ThenInMedia()
    {
        var media = Media(MacBookmarkFixture.Build("Users", "someone", "act1.wav"));
        var nextTo = Path.Combine(DocDir, "act1.wav");
        var inMedia = Path.Combine(DocDir, "Media", "act1.wav");

        Assert.Equal(nextTo, MediaRelocator.Resolve(media, DocDir, Exists(nextTo, inMedia)));
        Assert.Equal(inMedia, MediaRelocator.Resolve(media, DocDir, Exists(inMedia)));
    }

    [Fact]
    public void Resolve_NullWhenNothingExists_SoTheCallerOffersRelink()
    {
        var media = Media(MacBookmarkFixture.Build("Users", "someone", "act1.wav"));
        Assert.Null(MediaRelocator.Resolve(media, DocDir, Exists()));
    }

    [Fact]
    public void Resolve_DefaultsToTheRealFileSystem()
    {
        var file = MakeTempFile("real.wav");
        Assert.Equal(file, MediaRelocator.Resolve(Media(WindowsMediaPath.Encode(file), "real.wav"), null));
    }

    [Theory]
    [InlineData("/Users/a/b.wav", "b.wav")]
    [InlineData(@"C:\Media\b.wav", "b.wav")]
    [InlineData("b.wav", "b.wav")]
    [InlineData(@"C:\Media/sub\b.wav", "b.wav")]
    public void FileName_SplitsOnEitherSeparator(string path, string expected) =>
        Assert.Equal(expected, MediaRelocator.FileName(path));
}
