using System.Text.Json;
using OnlyCue.Core.AppModel;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.AppModel;

/// <summary>Ports <c>OnlyCueTests/LanguagePreferenceTests.swift</c>. The
/// <c>AppleLanguages</c> key is still written (spec W4: keys keep their macOS
/// names); Windows applies <see cref="AppLanguages.UiCultureName"/> at launch.</summary>
public sealed class LanguagePreferenceTests
{
    private readonly InMemorySettingsStore _settings = new();

    private string[]? AppleLanguages()
    {
        var raw = _settings.GetString(LanguagePreference.AppleLanguagesKey);
        return raw is null ? null : JsonSerializer.Deserialize<string[]>(raw);
    }

    [Fact]
    public void Default_IsSystem_WhenNoChoiceStored()
    {
        Assert.Equal(AppLanguage.System, LanguagePreference.Current(_settings));
    }

    [Fact]
    public void Keys_AreTheMacOSDefaultsKeys()
    {
        Assert.Equal("OnlyCueLanguageChoice", LanguagePreference.ChoiceKey);
        Assert.Equal("AppleLanguages", LanguagePreference.AppleLanguagesKey);
    }

    [Fact]
    public void AppleLanguagesValue_Mapping()
    {
        Assert.Null(AppLanguage.System.AppleLanguagesValue());
        Assert.Equal(["en"], AppLanguage.English.AppleLanguagesValue());
        Assert.Equal(["zh-Hant"], AppLanguage.TraditionalChinese.AppleLanguagesValue());
    }

    [Fact]
    public void UiCultureName_Mapping()
    {
        // Spec W6: the .resw folders are en-US and zh-Hant.
        Assert.Null(AppLanguage.System.UiCultureName());
        Assert.Equal("en-US", AppLanguage.English.UiCultureName());
        Assert.Equal("zh-Hant", AppLanguage.TraditionalChinese.UiCultureName());
    }

    [Fact]
    public void SetTraditionalChinese_PersistsChoiceAndAppleLanguages()
    {
        LanguagePreference.Set(AppLanguage.TraditionalChinese, _settings);
        Assert.Equal(AppLanguage.TraditionalChinese, LanguagePreference.Current(_settings));
        Assert.Equal(new[] { "zh-Hant" }, AppleLanguages());
        Assert.Equal("traditionalChinese", _settings.GetString(LanguagePreference.ChoiceKey));
    }

    [Fact]
    public void SetEnglish_ForcesEnglishAppleLanguages()
    {
        LanguagePreference.Set(AppLanguage.English, _settings);
        Assert.Equal(AppLanguage.English, LanguagePreference.Current(_settings));
        Assert.Equal(new[] { "en" }, AppleLanguages());
    }

    [Fact]
    public void SetSystem_RemovesAppleLanguagesOverride()
    {
        LanguagePreference.Set(AppLanguage.TraditionalChinese, _settings);
        LanguagePreference.Set(AppLanguage.System, _settings);
        Assert.Equal(AppLanguage.System, LanguagePreference.Current(_settings));
        Assert.False(_settings.Contains(LanguagePreference.AppleLanguagesKey));
    }

    [Fact]
    public void UnknownStoredChoice_ReadsAsSystem()
    {
        _settings.SetString(LanguagePreference.ChoiceKey, "klingon");
        Assert.Equal(AppLanguage.System, LanguagePreference.Current(_settings));
    }

    [Fact]
    public void AllCases_CoverThreeOptions()
    {
        Assert.Equal([AppLanguage.System, AppLanguage.English, AppLanguage.TraditionalChinese], AppLanguages.All);
    }
}
