using System.Text;
using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.Document;

/// <summary>Mirrors <c>OnlyCueTests/NotesOverlayPreferencesTests.swift</c>, plus
/// the <c>@AppStorage("notesOverlayPreferences")</c> persistence ported onto
/// <see cref="ISettingsStore"/>.</summary>
public sealed class NotesOverlayPreferencesTests
{
    [Fact]
    public void Default_MatchesShippedAppearance()
    {
        var prefs = NotesOverlayPreferences.Default;
        Assert.Equal(NotesOverlayPosition.Bottom, prefs.Position);
        Assert.Equal(1.0, prefs.FontScale, 3);
        Assert.Equal("#FFFFFF", prefs.TextColorHex);
        Assert.Null(prefs.BackgroundColorHex);
        Assert.False(prefs.ShowCueIdPrefix);
    }

    [Fact]
    public void Codable_RoundTrip_PreservesAllFields()
    {
        var original = new NotesOverlayPreferences(NotesOverlayPosition.Top, 1.75, "#FF0000", "#000080", true);

        var decoded = NotesOverlayPreferences.TryDecode(original.Encoded);

        Assert.Equal(original, decoded);
    }

    [Fact]
    public void Decode_FontScaleAboveMax_ClampsTo3()
    {
        const string json = """
            {"position":"bottom","fontScale":99.0,"textColorHex":"#FFFFFF","backgroundColorHex":null,"showCueIDPrefix":false}
            """;
        var decoded = NotesOverlayPreferences.TryDecode(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(decoded);
        Assert.Equal(3.0, decoded.FontScale, 3);
    }

    [Fact]
    public void Decode_FontScaleBelowMin_ClampsTo075()
    {
        const string json = """
            {"position":"bottom","fontScale":0.1,"textColorHex":"#FFFFFF","backgroundColorHex":null,"showCueIDPrefix":false}
            """;
        var decoded = NotesOverlayPreferences.TryDecode(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(decoded);
        Assert.Equal(0.75, decoded.FontScale, 3);
    }

    [Fact]
    public void Init_ClampsFontScale()
    {
        Assert.Equal(3.0, new NotesOverlayPreferences(NotesOverlayPosition.Top, 10, "#FFFFFF", null, false).FontScale);
    }

    [Fact]
    public void Position_AllCasesEncodeAsRawString()
    {
        foreach (var position in Enum.GetValues<NotesOverlayPosition>())
        {
            var prefs = new NotesOverlayPreferences(position, 1.0, "#FFFFFF", null, false);
            var decoded = NotesOverlayPreferences.TryDecode(prefs.Encoded);
            Assert.Equal(position, decoded?.Position);
        }

        var json = Encoding.UTF8.GetString(new NotesOverlayPreferences(NotesOverlayPosition.Center, 1, "#FFFFFF", null, false).Encoded);
        Assert.Contains("\"position\":\"center\"", json, StringComparison.Ordinal);
        Assert.Contains("\"showCueIDPrefix\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_Garbage_FallsBackToDefault()
    {
        Assert.Null(NotesOverlayPreferences.TryDecode("nope"u8.ToArray()));
        Assert.Equal(NotesOverlayPreferences.Default, NotesOverlayPreferences.Decode("nope"u8.ToArray()));
        Assert.Equal(
            NotesOverlayPreferences.Default,
            NotesOverlayPreferences.Decode("""{"position":"sideways","fontScale":1,"textColorHex":"#FFFFFF","showCueIDPrefix":false}"""u8.ToArray()));
    }

    [Fact]
    public void Store_LoadsDefaultWhenUnset_AndPersistsUnderTheMacKey()
    {
        var settings = new InMemorySettingsStore();
        var store = new NotesOverlayPreferencesStore(settings);
        Assert.Equal(NotesOverlayPreferences.Default, store.Load());

        var custom = new NotesOverlayPreferences(NotesOverlayPosition.Center, 2, "#00FF00", "#000000", true);
        store.Save(custom);

        Assert.True(settings.Contains("notesOverlayPreferences"));
        Assert.Equal(custom, new NotesOverlayPreferencesStore(settings).Load());
    }

    [Fact]
    public void Store_RestoreDefaults_ReturnsToDefault()
    {
        var store = new NotesOverlayPreferencesStore(new InMemorySettingsStore());
        store.Save(new NotesOverlayPreferences(NotesOverlayPosition.Top, 2, "#00FF00", null, true));

        store.RestoreDefaults();

        Assert.Equal(NotesOverlayPreferences.Default, store.Load());
    }
}
