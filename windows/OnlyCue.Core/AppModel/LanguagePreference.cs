using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.AppModel;

/// <summary>
/// The user's in-app language choice. <see cref="System"/> follows the OS; the
/// others force a UI culture. Mirrors Swift <c>AppLanguage</c>
/// (<c>OnlyCue/App/LanguagePreference.swift</c>).
/// </summary>
public enum AppLanguage
{
    System,
    English,
    TraditionalChinese
}

public static class AppLanguages
{
    public static IReadOnlyList<AppLanguage> All { get; } =
        [AppLanguage.System, AppLanguage.English, AppLanguage.TraditionalChinese];

    /// <summary>The stored raw value — Swift's case name.</summary>
    public static string RawValue(this AppLanguage language) => language switch
    {
        AppLanguage.System => "system",
        AppLanguage.English => "english",
        AppLanguage.TraditionalChinese => "traditionalChinese",
        _ => throw new ArgumentOutOfRangeException(nameof(language))
    };

    public static AppLanguage? Parse(string? rawValue) => rawValue switch
    {
        "system" => AppLanguage.System,
        "english" => AppLanguage.English,
        "traditionalChinese" => AppLanguage.TraditionalChinese,
        _ => null
    };

    /// <summary>The macOS <c>AppleLanguages</c> value, or <c>null</c> for
    /// System (which clears the override).</summary>
    public static IReadOnlyList<string>? AppleLanguagesValue(this AppLanguage language) => language switch
    {
        AppLanguage.English => ["en"],
        AppLanguage.TraditionalChinese => ["zh-Hant"],
        _ => null
    };

    /// <summary>The UI culture the Windows app applies at launch (the
    /// <c>.resw</c> folder names, spec W6), or <c>null</c> to follow the OS.</summary>
    public static string? UiCultureName(this AppLanguage language) => language switch
    {
        AppLanguage.English => "en-US",
        AppLanguage.TraditionalChinese => "zh-Hant",
        _ => null
    };
}

/// <summary>
/// Reads and writes the in-app language choice. Mirrors Swift
/// <c>LanguagePreference</c>.
/// </summary>
/// <remarks>
/// Two keys, as on macOS: <see cref="ChoiceKey"/> records the intent (so the
/// picker can show System distinctly from an explicit pick) and
/// <see cref="AppleLanguagesKey"/> mirrors the macOS mechanism, stored as a
/// JSON string array so a settings import is a copy. Windows itself reads only
/// the choice and applies <see cref="AppLanguages.UiCultureName"/> at launch; a
/// change takes effect after relaunch, as on macOS.
/// </remarks>
public static class LanguagePreference
{
    public const string ChoiceKey = "OnlyCueLanguageChoice";
    public const string AppleLanguagesKey = "AppleLanguages";

    public static AppLanguage Current(ISettingsStore settings) =>
        AppLanguages.Parse(settings.GetString(ChoiceKey)) ?? AppLanguage.System;

    public static void Set(AppLanguage language, ISettingsStore settings)
    {
        settings.SetString(ChoiceKey, language.RawValue());
        if (language.AppleLanguagesValue() is { } value)
        {
            settings.SetString(AppleLanguagesKey, JsonSerializer.Serialize(value));
        }
        else
        {
            settings.Remove(AppleLanguagesKey);
        }
    }
}
