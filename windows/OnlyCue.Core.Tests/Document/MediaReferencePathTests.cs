using System.Buffers.Binary;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Pins the two halves of spec W3's media references: the Windows path blob
/// (<c>OCWP</c> ‖ 0x01 ‖ UTF-8 path) and the read-only macOS bookmark parser
/// that recovers a Mac-imported file's cached POSIX path.
/// </summary>
public sealed class MediaReferencePathTests
{
    // MARK: - WindowsMediaPath

    [Fact]
    public void WindowsPath_EncodesMagicVersionAndUtf8Path()
    {
        var blob = WindowsMediaPath.Encode(@"C:\Shows\Act 1\歌.wav");

        Assert.Equal("OCWP"u8.ToArray(), blob[..4]);
        Assert.Equal(0x01, blob[4]);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(@"C:\Shows\Act 1\歌.wav"), blob[5..]);
    }

    [Fact]
    public void WindowsPath_RoundTrips()
    {
        var blob = WindowsMediaPath.Encode(@"D:\Media\clip.mov");
        Assert.True(WindowsMediaPath.IsWindowsPath(blob));
        Assert.Equal(@"D:\Media\clip.mov", WindowsMediaPath.Decode(blob));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x00 })]
    [InlineData(new byte[] { (byte)'O', (byte)'C', (byte)'W', (byte)'P' })]
    [InlineData(new byte[] { (byte)'O', (byte)'C', (byte)'W', (byte)'P', 0x01 })]                // empty path
    [InlineData(new byte[] { (byte)'O', (byte)'C', (byte)'W', (byte)'P', 0x02, (byte)'a' })]     // future version
    [InlineData(new byte[] { (byte)'b', (byte)'o', (byte)'o', (byte)'k', 0x01, (byte)'a' })]     // a Mac bookmark
    [InlineData(new byte[] { (byte)'O', (byte)'C', (byte)'W', (byte)'P', 0x01, 0xFF, 0xFE })]    // not UTF-8
    public void WindowsPath_DecodeRejectsAnythingElse(byte[] blob)
    {
        Assert.Null(WindowsMediaPath.Decode(blob));
    }

    [Fact]
    public void WindowsPath_EncodeRejectsAnEmptyPath()
    {
        Assert.Throws<ArgumentException>(() => WindowsMediaPath.Encode(""));
    }

    // MARK: - MacBookmarkReader

    [Fact]
    public void MacBookmark_ReadsThePathFromTheComponentArray()
    {
        var blob = MacBookmarkFixture.Build("Users", "someone", "Music", "act1.wav");
        Assert.Equal("/Users/someone/Music/act1.wav", MacBookmarkReader.CachedPath(blob));
    }

    [Fact]
    public void MacBookmark_ReadsUnicodeComponents()
    {
        var blob = MacBookmarkFixture.Build("Volumes", "演出", "歌 1.wav");
        Assert.Equal("/Volumes/演出/歌 1.wav", MacBookmarkReader.CachedPath(blob));
    }

    [Fact]
    public void MacBookmark_FollowsTheTocChain()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"], splitTocChain: true);
        Assert.Equal("/Users/a.wav", MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullForGarbage()
    {
        Assert.Null(MacBookmarkReader.CachedPath([0x00, 0x01, 0x02]));
        Assert.Null(MacBookmarkReader.CachedPath([]));
        Assert.Null(MacBookmarkReader.CachedPath(WindowsMediaPath.Encode(@"C:\a.wav")));
    }

    [Fact]
    public void MacBookmark_NullForWrongMagic()
    {
        var blob = MacBookmarkFixture.Build("Users", "a.wav");
        blob[0] = (byte)'x';
        Assert.Null(MacBookmarkReader.CachedPath(blob));
    }

    [Fact]
    public void MacBookmark_NullForEveryTruncation()
    {
        var blob = MacBookmarkFixture.Build("Users", "someone", "a.wav");
        for (var length = 0; length < blob.Length; length++)
        {
            // Must never throw, whatever the cut.
            _ = MacBookmarkReader.CachedPath(blob[..length]);
        }

        Assert.Null(MacBookmarkReader.CachedPath(blob[..(blob.Length / 2)]));
    }

    [Fact]
    public void MacBookmark_NullForBadHeaderSize()
    {
        var blob = MacBookmarkFixture.Build("Users", "a.wav");
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12), 0xFFFFFFF0);
        Assert.Null(MacBookmarkReader.CachedPath(blob));
    }

    [Fact]
    public void MacBookmark_NullForBadTocMagic()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.TocOffset + 4), 0x12345678);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullForAHugeTocCount()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.TocOffset + 16), 0x7FFFFFFF);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullForATocChainCycleWithoutThePath()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"], splitTocChain: true);
        // Point the first TOC's next-TOC at itself: the path TOC becomes unreachable.
        BinaryPrimitives.WriteUInt32LittleEndian(
            layout.Blob.AsSpan(layout.TocOffset + 12),
            (uint)(layout.TocOffset - MacBookmarkFixture.HeaderSize));
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullWhenTheArrayHasTheWrongType()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.ArrayItemOffset + 4), 0x0101);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullWhenAComponentIsNotAString()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.FirstStringOffset + 4), 0x0303);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullWhenAComponentOffsetIsOutOfRange()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.ArrayItemOffset + 8), 0x00FFFFFF);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullWhenAnItemLengthOverrunsTheBlob()
    {
        var layout = MacBookmarkFixture.BuildWithLayout(["Users", "a.wav"]);
        BinaryPrimitives.WriteUInt32LittleEndian(layout.Blob.AsSpan(layout.FirstStringOffset), 0x7FFFFFF0);
        Assert.Null(MacBookmarkReader.CachedPath(layout.Blob));
    }

    [Fact]
    public void MacBookmark_NullForAnEmptyComponentArray()
    {
        Assert.Null(MacBookmarkReader.CachedPath(MacBookmarkFixture.Build()));
    }
}
