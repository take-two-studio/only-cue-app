using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/CueExportFilterTests.swift</c>. Empty
/// allow-set is "no filter"; the filter preserves input order.</summary>
public sealed class CueExportFilterTests
{
    [Fact]
    public void EmptyAllowSet_ReturnsAllCues()
    {
        var filtered = CueExportFilter.Cues([Make(), Make()], new HashSet<Guid>());
        Assert.Equal(2, filtered.Count);
    }

    [Fact]
    public void ExcludesCuesWithDisallowedTypeId()
    {
        var lighting = Guid.NewGuid();
        var sound = Guid.NewGuid();
        var cues = new[] { Make(typeId: lighting, name: "L1"), Make(typeId: sound, name: "S1"), Make(typeId: lighting, name: "L2") };

        var filtered = CueExportFilter.Cues(cues, new HashSet<Guid> { lighting });

        Assert.Equal(["L1", "L2"], filtered.Select(cue => cue.Name));
    }

    [Fact]
    public void UnionOfMultipleAllowedTypes()
    {
        var lighting = Guid.NewGuid();
        var sound = Guid.NewGuid();
        var video = Guid.NewGuid();
        var cues = new[] { Make(typeId: lighting, name: "L"), Make(typeId: sound, name: "S"), Make(typeId: video, name: "V") };

        var filtered = CueExportFilter.Cues(cues, new HashSet<Guid> { lighting, video });

        Assert.Equal(["L", "V"], filtered.Select(cue => cue.Name));
    }

    [Fact]
    public void PreservesInputOrder()
    {
        var typeId = Guid.NewGuid();
        var cues = new[] { Make(typeId: typeId, name: "third"), Make(typeId: typeId, name: "first"), Make(typeId: typeId, name: "second") };

        var filtered = CueExportFilter.Cues(cues, new HashSet<Guid> { typeId });

        Assert.Equal(["third", "first", "second"], filtered.Select(cue => cue.Name));
    }
}
