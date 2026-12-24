using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.AppModel.Keyboard;

/// <summary>Ports <c>OnlyCueTests/KeymapStoreTests.swift</c> against the
/// in-memory settings store.</summary>
public sealed class KeymapStoreTests
{
    private readonly InMemorySettingsStore _settings = new();

    [Fact]
    public void FreshStore_WithNoStoredData_IsDefault()
    {
        Assert.Equal(Keymap.Default, new KeymapStore(_settings).Keymap);
    }

    [Fact]
    public void StorageKey_IsTheMacOSDefaultsKey()
    {
        Assert.Equal("keymap.v1", KeymapStore.StorageKey);
    }

    [Fact]
    public void Rebind_PersistsAndSurvivesReload()
    {
        var store = new KeymapStore(_settings);
        var chord = new KeyChord("k", KeyModifiers.Command | KeyModifiers.Shift);
        store.Rebind(KeymapAction.DuplicateCueAtPlayhead, chord);

        var reopened = new KeymapStore(_settings);
        Assert.Equal(chord, reopened.Keymap.ChordFor(KeymapAction.DuplicateCueAtPlayhead));

        store.Reload();
        Assert.Equal(chord, store.Keymap.ChordFor(KeymapAction.DuplicateCueAtPlayhead));
    }

    [Fact]
    public void ResetAll_Persists()
    {
        var store = new KeymapStore(_settings);
        store.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        store.ResetAll();
        Assert.Equal(Keymap.Default, new KeymapStore(_settings).Keymap);
    }

    [Fact]
    public void ResetToDefault_Persists()
    {
        var store = new KeymapStore(_settings);
        store.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        store.ResetToDefault(KeymapAction.ExportCues);
        Assert.Equal(Keymap.Default, new KeymapStore(_settings).Keymap);
    }

    [Fact]
    public void CorruptStoredData_IsReadAsDefault()
    {
        _settings.SetString(KeymapStore.StorageKey, "garbage");
        Assert.Equal(Keymap.Default, new KeymapStore(_settings).Keymap);
    }

    [Fact]
    public void Keymap_IsASnapshot_MutatingItDoesNotBypassTheStore()
    {
        var store = new KeymapStore(_settings);
        store.Keymap.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        Assert.Equal(Keymap.Default, store.Keymap);
    }

    [Fact]
    public void Mutations_RaiseChanged()
    {
        var store = new KeymapStore(_settings);
        var raised = 0;
        store.Changed += (_, _) => raised++;

        store.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        store.ResetAll();

        Assert.Equal(2, raised);
    }
}
