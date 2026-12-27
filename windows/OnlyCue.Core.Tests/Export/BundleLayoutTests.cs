using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>
/// Mirrors <c>OnlyCueTests/BundleLayoutTests.swift</c> (#640): the pure core of
/// Export Bundle — dedupe shared files, rename collisions deterministically,
/// assign each item its <c>bundlePath</c>, list unresolved items. The tests
/// after the three ported ones cover the parts of <c>BundleWriter</c>,
/// <c>BundleExportAction</c> and <c>PotPlayerBundleWriter</c> that were pulled
/// into Core as pure functions.
/// </summary>
public sealed class BundleLayoutTests
{
    private static BundleLayout.Source Src(string name, string? path) => new(Guid.NewGuid(), name, path);

    [Fact]
    public void Dedupe_SameSourceCopiedOnce()
    {
        var itemA = Src("song.wav", "/a/song.wav");
        var itemB = Src("song.wav", "/a/song.wav");

        var layout = BundleLayout.Plan([itemA, itemB]);

        var entry = Assert.Single(layout.Entries);
        Assert.Equal(2, entry.ItemIds.Count);
        Assert.Equal("media/song.wav", layout.BundlePathByItem[itemA.Id]);
        Assert.Equal("media/song.wav", layout.BundlePathByItem[itemB.Id]);
    }

    [Fact]
    public void Collision_DifferentSourcesSameNameRenamed()
    {
        var itemA = Src("track.wav", "/a/track.wav");
        var itemB = Src("track.wav", "/b/track.wav");

        var layout = BundleLayout.Plan([itemA, itemB]);

        Assert.Equal(2, layout.Entries.Count);
        Assert.Equal("media/track.wav", layout.BundlePathByItem[itemA.Id]);
        Assert.Equal("media/track-2.wav", layout.BundlePathByItem[itemB.Id]);
    }

    [Fact]
    public void Missing_UnresolvedItemsListedNotCopied()
    {
        var ok = Src("ok.wav", "/a/ok.wav");
        var gone = Src("gone.wav", null);

        var layout = BundleLayout.Plan([ok, gone]);

        Assert.Equal([gone.Id], layout.Missing);
        Assert.Single(layout.Entries);
        Assert.False(layout.BundlePathByItem.ContainsKey(gone.Id));
    }

    [Fact]
    public void Collision_ThirdCopyAndExtensionlessNames()
    {
        var layout = BundleLayout.Plan(
        [
            Src("a.wav", "/1/a.wav"), Src("a.wav", "/2/a.wav"), Src("a.wav", "/3/a.wav"),
            Src("notes", "/1/notes"), Src("notes", "/2/notes")
        ]);

        Assert.Equal(["a.wav", "a-2.wav", "a-3.wav", "notes", "notes-2"], layout.Entries.Select(entry => entry.DestName));
    }

    /// <summary>#916 — a <c>.pbf</c> drops the extension, so two files that differ
    /// only there (or only in case) would share one.</summary>
    [Fact]
    public void UniqueStems_NamesDifferWithoutTheirExtension()
    {
        string[] names = ["Song.wav", "Song.mp4", "song.mov", "Song-2.mp3", "Other.wav"];
        var sources = names.Select((name, index) => Src(name, $"/{index}/{name}")).ToList();

        var unique = BundleLayout.Plan(sources, uniqueStems: true);
        Assert.Equal(
            ["Song.wav", "Song-2.mp4", "song-3.mov", "Song-2-2.mp3", "Other.wav"],
            unique.Entries.Select(entry => entry.DestName));

        // Export Bundle keeps its names.
        Assert.Equal(names, BundleLayout.Plan(sources).Entries.Select(entry => entry.DestName));
    }

    [Fact]
    public void Comparer_CaseInsensitive_DedupesPathsAndRenamesCaseOnlyCollisions()
    {
        // Windows file systems are case-insensitive: "C:\A\x.wav" and
        // "c:\a\x.wav" are one file, and "Track.wav" / "track.wav" would
        // collide in media/. The Swift default (exact match) stays the default.
        var a = Src("x.wav", @"C:\A\x.wav");
        var b = Src("x.wav", @"c:\a\x.wav");
        var c = Src("Track.wav", @"C:\B\Track.wav");
        var d = Src("track.wav", @"C:\C\track.wav");

        var layout = BundleLayout.Plan([a, b, c, d], StringComparer.OrdinalIgnoreCase);

        Assert.Equal(["x.wav", "Track.wav", "track-2.wav"], layout.Entries.Select(entry => entry.DestName));
        Assert.Equal("media/x.wav", layout.BundlePathByItem[b.Id]);
    }

    [Fact]
    public void Sources_UseDisplayNameAndLocator()
    {
        var located = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav" }, AlternateName = "Alt" };
        var lost = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "b.wav" } };
        var model = new ProjectModel { Items = [located, lost] };

        var sources = BundleLayout.Sources(model, item => item.Id == located.Id ? "/x/a.wav" : null);

        Assert.Equal(
            [new BundleLayout.Source(located.Id, "a.wav", "/x/a.wav"), new BundleLayout.Source(lost.Id, "b.wav", null)],
            sources);
    }

    [Fact]
    public void Stamp_SetsBundlePathOnACopy_AndClearsUnresolved()
    {
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var model = new ProjectModel
        {
            Name = "Show",
            Items =
            [
                new MediaItem { Id = idA, Media = new MediaReference { DisplayName = "a.wav" } },
                new MediaItem { Id = idB, Media = new MediaReference { DisplayName = "b.wav", BundlePath = "media/stale.wav" } }
            ]
        };
        var layout = BundleLayout.Plan([new BundleLayout.Source(idA, "a.wav", "/a.wav"), new BundleLayout.Source(idB, "b.wav", null)]);

        var stamped = layout.Stamp(model);

        Assert.Equal("media/a.wav", stamped.Items[0].Media.BundlePath);
        Assert.Null(stamped.Items[1].Media.BundlePath);
        Assert.Null(model.Items[0].Media.BundlePath);
        Assert.Equal("media/stale.wav", model.Items[1].Media.BundlePath);
    }

    [Fact]
    public void BundleExportNaming_MatchesBundleExportAction()
    {
        Assert.Equal("Untitled", BundleExportNaming.DefaultFolderName(new ProjectModel { Name = "" }));
        Assert.Equal("My Show", BundleExportNaming.DefaultFolderName(new ProjectModel { Name = "My Show" }));
        Assert.Equal("My Show.cuelist", BundleExportNaming.CuelistFileName(Path.Combine("out", "My Show")));
        Assert.Equal("My Show.cuelist", BundleExportNaming.CuelistFileName(Path.Combine("out", "My Show") + Path.DirectorySeparatorChar));
        Assert.Equal("media", BundleExportNaming.MediaFolderName);
        Assert.Equal("1 media file can\u2019t be included", BundleExportNaming.MissingMediaTitle(1));
        Assert.Equal("3 media files can\u2019t be included", BundleExportNaming.MissingMediaTitle(3));
    }

    [Fact]
    public void PotPlayerExport_MergesSharedFileCues_AndDropsOnlyDisabledTypes()
    {
        var shown = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var dangling = Guid.NewGuid();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var model = new ProjectModel
        {
            CuePointTypes =
            [
                new CuePointType { Id = shown, Name = "Lighting", IsExportEnabled = true },
                new CuePointType { Id = hidden, Name = "Video", IsExportEnabled = false }
            ],
            Items =
            [
                new MediaItem { Id = idA, Media = new MediaReference { DisplayName = "v.mp4" }, Cues = [Make(typeId: shown, name: "a"), Make(typeId: hidden, name: "x")] },
                new MediaItem { Id = idB, Media = new MediaReference { DisplayName = "v.mp4" }, Cues = [Make(typeId: dangling, name: "b")] }
            ]
        };
        var layout = BundleLayout.Plan([new BundleLayout.Source(idA, "v.mp4", "/v.mp4"), new BundleLayout.Source(idB, "v.mp4", "/v.mp4")]);
        var entry = Assert.Single(layout.Entries);

        Assert.Equal(["a", "b"], PotPlayerExport.CuesFor(entry, model).Select(cue => cue.Name));
        Assert.Equal("v.pbf", PotPlayerExport.PbfFileName(entry.DestName));
        Assert.Equal("intro-2.pbf", PotPlayerExport.PbfFileName("intro-2.mp4"));
        Assert.Equal("[Bookmark]\r\n0=0*[Lighting] 1 a*\r\n1=0*1 b*\r\n2=\r\n\r\n", PotPlayerExport.PbfBody(entry, model));
    }
}

/// <summary>Mirrors <c>OnlyCueTests/MediaReferenceBundlePathTests.swift</c>
/// (#640): <c>bundlePath</c> is optional and omitted from JSON when null.</summary>
public sealed class MediaReferenceBundlePathTests
{
    private static MediaReference MakeMedia() =>
        new() { DisplayName = "x.wav", Kind = MediaKind.Audio, Duration = 60, BookmarkData = [1] };

    [Fact]
    public void Encode_OmitsBundlePath_WhenNil()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(MakeMedia(), CuelistJson.Options);
        Assert.DoesNotContain("bundlePath", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Encode_IncludesBundlePath_WhenPresent()
    {
        var media = MakeMedia();
        media.BundlePath = "media/x.wav";
        var json = System.Text.Json.JsonSerializer.Serialize(media, CuelistJson.Options);
        var decoded = System.Text.Json.JsonSerializer.Deserialize<MediaReference>(json, CuelistJson.Options);
        Assert.Equal("media/x.wav", decoded!.BundlePath);
    }

    [Fact]
    public void Decode_MissingBundlePath_IsNil()
    {
        const string json = """{"displayName":"x.wav","kind":"audio","duration":60,"bookmarkData":"AQID"}""";
        var media = System.Text.Json.JsonSerializer.Deserialize<MediaReference>(json, CuelistJson.Options);
        Assert.Null(media!.BundlePath);
    }
}
