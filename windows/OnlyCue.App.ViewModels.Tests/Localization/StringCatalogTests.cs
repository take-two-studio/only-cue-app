using OnlyCue.App.ViewModels.Localization;

namespace OnlyCue.App.ViewModels.Tests.Localization;

/// <summary>
/// Windows reads the macOS String Catalog (<c>OnlyCue/Resources/Localizable.xcstrings</c>)
/// directly, so a translation lands on both platforms in one edit (spec W6).
/// </summary>
public sealed class StringCatalogTests
{
    private const string Sample = """
    {
      "sourceLanguage": "en",
      "strings": {
        "Cancel": { "localizations": { "zh-Hant": { "stringUnit": { "state": "translated", "value": "取消" } } } },
        "%@ Mode": { "localizations": { "zh-Hant": { "stringUnit": { "state": "translated", "value": "%@ 模式" } } } },
        "%1$@ of %2$@": { "localizations": { "zh-Hant": { "stringUnit": { "state": "translated", "value": "%2$@ 中的 %1$@" } } } },
        "%lld cues": {
          "localizations": {
            "zh-Hant": { "variations": { "plural": {
              "one": { "stringUnit": { "state": "translated", "value": "%lld 個 Cue" } },
              "other": { "stringUnit": { "state": "translated", "value": "%lld 個 Cues" } }
            } } }
          }
        },
        "Untranslated": {},
        "Needs review": { "localizations": { "zh-Hant": { "stringUnit": { "state": "new", "value": "" } } } }
      }
    }
    """;

    [Fact]
    public void English_ReturnsTheKey()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("Cancel", catalog.Get("Cancel", "en"));
    }

    [Fact]
    public void TraditionalChinese_ReturnsTheTranslation()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("取消", catalog.Get("Cancel", "zh-Hant"));
    }

    [Fact]
    public void MissingOrEmptyTranslation_FallsBackToTheKey()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("Untranslated", catalog.Get("Untranslated", "zh-Hant"));
        Assert.Equal("Needs review", catalog.Get("Needs review", "zh-Hant"));
        Assert.Equal("Not in catalog", catalog.Get("Not in catalog", "zh-Hant"));
    }

    [Fact]
    public void Format_SubstitutesSequentialPlaceholders()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("Show 模式", catalog.Format("zh-Hant", "%@ Mode", "Show"));
        Assert.Equal("Cue Mode", catalog.Format("en", "%@ Mode", "Cue"));
    }

    [Fact]
    public void Format_HonoursPositionalPlaceholders()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("B 中的 A", catalog.Format("zh-Hant", "%1$@ of %2$@", "A", "B"));
        Assert.Equal("A of B", catalog.Format("en", "%1$@ of %2$@", "A", "B"));
    }

    [Fact]
    public void Format_PicksThePluralVariationByTheFirstIntegerArgument()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("1 個 Cue", catalog.Format("zh-Hant", "%lld cues", 1));
        Assert.Equal("3 個 Cues", catalog.Format("zh-Hant", "%lld cues", 3));
    }

    [Fact]
    public void Format_RendersNumbersInvariantly()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("1234 cues", catalog.Format("en", "%lld cues", 1234));
    }

    [Fact]
    public void Format_LeavesALiteralPercentAlone()
    {
        var catalog = StringCatalog.Parse(Sample);

        Assert.Equal("100% done", catalog.Format("en", "100%% done"));
    }

    [Fact]
    public void Embedded_IsTheMacCatalog()
    {
        var catalog = StringCatalog.Embedded;

        Assert.Equal("%@ 模式", catalog.Get("%@ Mode", "zh-Hant"));
        Assert.True(catalog.Count > 300);
    }
}

/// <summary>Menu-bar and dialog words macOS takes from AppKit rather than the
/// catalog; Windows supplies them so a zh-Hant window has no English chrome.</summary>
public sealed class PlatformChromeStringsTests
{
    [Theory]
    [InlineData("File", "檔案")]
    [InlineData("Edit", "編輯")]
    [InlineData("View", "顯示方式")]
    [InlineData("Help", "說明")]
    [InlineData("Save As…", "另存新檔…")]
    [InlineData("Show Main Window", "顯示主視窗")]
    [InlineData("No active cue", "沒有作用中的 Cue")]
    [InlineData("Playback progress", "播放進度")]
    public void ChromeWords_AreTranslated(string key, string expected) =>
        Assert.Equal(expected, StringCatalog.Embedded.Get(key, "zh-Hant"));

    [Fact]
    public void ChromeWords_StayEnglishInEnglish() =>
        Assert.Equal("File", StringCatalog.Embedded.Get("File", "en"));

    [Fact]
    public void TheCatalog_WinsOverTheSupplement() =>
        Assert.Equal("取消", StringCatalog.Parse("""{"strings":{"Cancel":{"localizations":{"zh-Hant":{"stringUnit":{"state":"translated","value":"取消"}}}}}}""").Get("Cancel", "zh-Hant"));
}
