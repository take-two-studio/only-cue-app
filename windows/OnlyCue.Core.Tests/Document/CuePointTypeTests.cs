using System.Text.Json;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>Mirrors <c>OnlyCueTests/CuePointTypeTests.swift</c> and
/// <c>OnlyCueTests/CuePointTypeDefaultPaletteTests.swift</c>.</summary>
public sealed class CuePointTypeTests
{
    [Fact]
    public void Codable_RoundTrip_PreservesAllFields()
    {
        var original = new CuePointType
        {
            Id = Guid.Parse("AAAA1111-AAAA-1111-AAAA-1111AAAA1111"),
            Name = "Lighting",
            ColorHex = "#FF6B6B",
            DefaultFadeTime = 2.5,
            DefaultNamePattern = "Wash",
            Hotkey = 1,
            IsVisible = true,
            IsExportEnabled = true
        };

        var json = JsonSerializer.Serialize(original, CuelistJson.Options);
        var decoded = JsonSerializer.Deserialize<CuePointType>(json, CuelistJson.Options)!;

        Assert.True(decoded.ValueEquals(original));
    }

    [Fact]
    public void InitWithDefaults_AppliesSpecDefaults()
    {
        var id = Guid.NewGuid();

        var type = new CuePointType { Id = id, Name = "General", ColorHex = "#4ECDC4" };

        Assert.Equal(id, type.Id);
        Assert.Equal("General", type.Name);
        Assert.Equal("#4ECDC4", type.ColorHex);
        Assert.Equal(0, type.DefaultFadeTime);
        Assert.Equal("Cue", type.DefaultNamePattern);
        Assert.Null(type.Hotkey);
        Assert.True(type.IsVisible);
        Assert.True(type.IsExportEnabled);
    }

    // MARK: - Default palette (#782)

    [Fact]
    public void PaletteIsTheEightMvpColors()
    {
        Assert.Equal(
            ["#FF6B6B", "#FFA94D", "#FFD93D", "#6BCB77", "#4ECDC4", "#4D96FF", "#9D7EE0", "#FF6FB5"],
            CuePointTypePalette.DefaultPalette);
    }

    [Fact]
    public void EveryPaletteEntryHasAName()
    {
        foreach (var entry in CuePointTypePalette.NamedDefaultPalette)
        {
            Assert.False(string.IsNullOrEmpty(entry.Name), $"{entry.Hex} has no name");
        }
    }

    [Fact]
    public void PaletteNameLooksUpByHex()
    {
        var green = CuePointTypePalette.DefaultPalette[3];
        Assert.Equal("Green", CuePointTypePalette.PaletteName(green));
    }

    [Fact]
    public void PaletteNameIsNullForAnUnknownHex()
    {
        Assert.Null(CuePointTypePalette.PaletteName("#123456"));
    }
}
