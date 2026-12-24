using System.Text.Json;
using OnlyCue.Core.AppModel.Keyboard;

namespace OnlyCue.Core.Tests.AppModel.Keyboard;

/// <summary>
/// Ports <c>OnlyCueTests/KeymapTests.swift</c>: schema, conflict detection and
/// persistence for <see cref="Keymap"/> and <see cref="KeyChord"/>. The
/// SwiftUI <c>KeyboardShortcut</c> cases become
/// <see cref="KeyChord.ToWindowsAccelerator"/>, and the display-string case
/// gains its Windows twin (spec W5).
/// </summary>
public sealed class KeymapTests
{
    private const KeyModifiers CmdShift = KeyModifiers.Command | KeyModifiers.Shift;

    // MARK: - Defaults

    [Fact]
    public void DefaultKeymap_BindsEveryAction()
    {
        foreach (var action in KeymapActions.All)
        {
            Assert.True(Keymap.DefaultBindings.ContainsKey(action), $"no default binding for {action.RawValue()}");
        }

        Assert.Equal(KeymapActions.All.Count, Keymap.Default.Bindings.Count);
    }

    [Fact]
    public void DefaultKeymap_IsConflictFree()
    {
        Assert.Empty(Keymap.Default.Conflicts());
    }

    [Fact]
    public void ChordForAction_MatchesDefaults()
    {
        Assert.Equal(new KeyChord("e", CmdShift), Keymap.Default.ChordFor(KeymapAction.ExportCues));
        Assert.Equal(new KeyChord("s"), Keymap.Default.ChordFor(KeymapAction.SnapSelectedCueToPlayhead));
        Assert.Equal(new KeyChord("3"), Keymap.Default.ChordFor(KeymapAction.AddCueOfType3));
    }

    // MARK: - JSON round-trip

    [Fact]
    public void JsonRoundTrip_PreservesEveryBinding()
    {
        Assert.Equal(Keymap.Default, Keymap.Decode(Keymap.Default.Encode()));
    }

    [Fact]
    public void JsonRoundTrip_AfterRebind()
    {
        var map = Keymap.Default;
        map.Rebind(KeymapAction.DuplicateCueAtPlayhead, new KeyChord("k", CmdShift));

        var decoded = Keymap.Decode(map.Encode());

        Assert.Equal(map, decoded);
        Assert.Equal(new KeyChord("k", CmdShift), decoded.ChordFor(KeymapAction.DuplicateCueAtPlayhead));
    }

    [Fact]
    public void Encode_IsAPlainObjectKeyedByActionRawValue_WithSortedKeys()
    {
        using var json = JsonDocument.Parse(Keymap.Default.Encode());
        var names = json.RootElement.EnumerateObject().Select(property => property.Name).ToList();

        Assert.Equal(names.OrderBy(name => name, StringComparer.Ordinal), names);
        var export = json.RootElement.GetProperty("exportCues");
        Assert.Equal("e", export.GetProperty("key").GetString());
        Assert.Equal(
            ["command", "shift"],
            export.GetProperty("modifiers").EnumerateArray().Select(element => element.GetString()!).Order());
    }

    // MARK: - Lenient decode

    [Fact]
    public void Decode_NullData_IsDefault()
    {
        Assert.Equal(Keymap.Default, Keymap.Decode((string?)null));
    }

    [Fact]
    public void Decode_CorruptData_IsDefault()
    {
        Assert.Equal(Keymap.Default, Keymap.Decode("not json at all"));
    }

    [Fact]
    public void Decode_UnknownActionKey_IsDropped_KnownKeptOverridden()
    {
        const string json = """
            { "importMedia": { "key": "i", "modifiers": ["command"] },
              "thisIsNotAnAction": { "key": "z", "modifiers": [] } }
            """;

        var map = Keymap.Decode(json);

        Assert.Equal(new KeyChord("i", KeyModifiers.Command), map.ChordFor(KeymapAction.ImportMedia));
        Assert.Equal(KeymapActions.All.Count, map.Bindings.Count);
    }

    [Fact]
    public void Decode_PartialMap_BackfillsMissingActionsFromDefaults()
    {
        const string json = """{ "exportCues": { "key": "x", "modifiers": ["command"] } }""";

        var map = Keymap.Decode(json);

        Assert.Equal(new KeyChord("x", KeyModifiers.Command), map.ChordFor(KeymapAction.ExportCues));
        Assert.Equal(Keymap.Default.ChordFor(KeymapAction.ImportMedia), map.ChordFor(KeymapAction.ImportMedia));
        Assert.Equal(KeymapActions.All.Count, map.Bindings.Count);
    }

    // MARK: - Vertical zoom removal (#622)

    [Fact]
    public void KeymapActions_ExposeNoVerticalZoomActions()
    {
        Assert.DoesNotContain(
            KeymapActions.All,
            action => action.RawValue().Contains("vertical", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Decode_LegacyVerticalZoomBindings_AreDroppedCleanly()
    {
        const string json = """
            { "waveformVerticalZoomIn": { "key": "=", "modifiers": ["command", "option"] },
              "waveformVerticalZoomOut": { "key": "-", "modifiers": ["command", "option"] },
              "waveformVerticalZoomReset": { "key": "0", "modifiers": ["command", "option"] },
              "importMedia": { "key": "i", "modifiers": ["command"] } }
            """;

        var map = Keymap.Decode(json);

        Assert.Equal(new KeyChord("i", KeyModifiers.Command), map.ChordFor(KeymapAction.ImportMedia));
        Assert.Equal(KeymapActions.All.Count, map.Bindings.Count);
        Assert.All(
            map.Bindings.Keys,
            action => Assert.DoesNotContain("vertical", action.RawValue(), StringComparison.OrdinalIgnoreCase));
    }

    // MARK: - Conflict detection

    [Fact]
    public void ActionsConflicting_PredictsACollisionBeforeRebinding()
    {
        var map = Keymap.Default;
        var exportChord = map.ChordFor(KeymapAction.ExportCues);

        Assert.Equal([KeymapAction.ExportCues], map.ActionsConflicting(exportChord, KeymapAction.ImportMedia));
        Assert.Empty(map.ActionsConflicting(
            new KeyChord("j", KeyModifiers.Command | KeyModifiers.Control), KeymapAction.ImportMedia));
    }

    [Fact]
    public void Rebind_IntoAnotherActionsChord_IsReportedAsConflict()
    {
        var map = Keymap.Default;
        var exportChord = map.ChordFor(KeymapAction.ExportCues);
        Assert.Empty(map.Conflicts());

        map.Rebind(KeymapAction.ImportMedia, exportChord);
        Assert.Equal([KeymapAction.ExportCues], map.ActionsConflicting(exportChord, KeymapAction.ImportMedia));

        var collisions = map.Conflicts();
        Assert.Single(collisions);
        Assert.Equal(
            new HashSet<KeymapAction> { KeymapAction.ImportMedia, KeymapAction.ExportCues },
            collisions[exportChord].ToHashSet());
    }

    [Fact]
    public void Rebind_ThatDoesNotCollide_KeepsMapConflictFree()
    {
        var map = Keymap.Default;
        map.Rebind(KeymapAction.DuplicateCueAtPlayhead, new KeyChord("9", KeyModifiers.Command | KeyModifiers.Control));
        Assert.Empty(map.Conflicts());
    }

    [Fact]
    public void RebindChangesOnlyThatAction()
    {
        var map = Keymap.Default;
        var before = map.ChordFor(KeymapAction.ExportCues);

        map.Rebind(KeymapAction.ImportMedia, new KeyChord("i", CmdShift));

        Assert.Equal(before, map.ChordFor(KeymapAction.ExportCues));
        Assert.Equal(new KeyChord("i", CmdShift), map.ChordFor(KeymapAction.ImportMedia));
    }

    [Fact]
    public void Default_IsAFreshCopy_SoMutatingOneDoesNotLeak()
    {
        var map = Keymap.Default;
        map.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        Assert.Equal(new KeyChord("e", CmdShift), Keymap.Default.ChordFor(KeymapAction.ExportCues));
    }

    // MARK: - Reset

    [Fact]
    public void ResetToDefault_RestoresOneAction()
    {
        var map = Keymap.Default;
        map.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        map.ResetToDefault(KeymapAction.ExportCues);
        Assert.Equal(Keymap.Default.ChordFor(KeymapAction.ExportCues), map.ChordFor(KeymapAction.ExportCues));
    }

    [Fact]
    public void ResetAll_RestoresWholeDefaultMap()
    {
        var map = Keymap.Default;
        map.Rebind(KeymapAction.ExportCues, new KeyChord("q"));
        map.Rebind(KeymapAction.ImportMedia, new KeyChord("w"));
        map.ResetAll();
        Assert.Equal(Keymap.Default, map);
    }

    // MARK: - KeyChord ⇄ Windows accelerator (was KeyChord ⇄ SwiftUI)

    [Fact]
    public void KeyChord_ToWindowsAccelerator_RoundTripsKeyAndModifiers()
    {
        // 'E' = 0x45; Control (1) | Shift (4) = 5.
        Assert.Equal(new WindowsAccelerator(0x45, 5), new KeyChord("e", CmdShift).ToWindowsAccelerator());
    }

    [Fact]
    public void KeyChord_SpecialKey_ToWindowsAccelerator()
    {
        Assert.Equal(new WindowsAccelerator(0x25, 2), new KeyChord("leftArrow", KeyModifiers.Option).ToWindowsAccelerator());
    }

    [Fact]
    public void KeyChord_UnparseableKey_HasNoAccelerator()
    {
        Assert.Null(new KeyChord("notakey").ToWindowsAccelerator());
        Assert.Null(new KeyChord("").ToWindowsAccelerator());
    }

    [Fact]
    public void KeyChord_DisplayString()
    {
        Assert.Equal("⇧⌘E", new KeyChord("e", CmdShift).DisplayString);
        Assert.Equal("⌥←", new KeyChord("leftArrow", KeyModifiers.Option).DisplayString);
        Assert.Equal("S", new KeyChord("s").DisplayString);
        Assert.Equal("⌥⌘0", new KeyChord("0", KeyModifiers.Command | KeyModifiers.Option).DisplayString);
    }

    [Fact]
    public void KeyChord_WindowsDisplayString()
    {
        Assert.Equal("Ctrl+Shift+E", new KeyChord("e", CmdShift).WindowsDisplayString);
        Assert.Equal("Alt+Left", new KeyChord("leftArrow", KeyModifiers.Option).WindowsDisplayString);
        Assert.Equal("S", new KeyChord("s").WindowsDisplayString);
        Assert.Equal("Ctrl+Alt+0", new KeyChord("0", KeyModifiers.Command | KeyModifiers.Option).WindowsDisplayString);
        Assert.Equal("Space", new KeyChord("space").WindowsDisplayString);
        Assert.Equal("Ctrl+=", new KeyChord("=", KeyModifiers.Command).WindowsDisplayString);
    }

    [Fact]
    public void KeyChord_JsonRoundTrip()
    {
        var chord = new KeyChord("rightArrow", KeyModifiers.Option | KeyModifiers.Shift);
        Assert.Equal(chord, KeyChord.FromJson(chord.ToJson()));
    }

    [Fact]
    public void KeyChord_ModifierOrder_IsIrrelevantToEquality()
    {
        Assert.Equal(
            KeyChord.FromJson("""{"key":"e","modifiers":["shift","command"]}"""),
            KeyChord.FromJson("""{"key":"e","modifiers":["command","shift"]}"""));
    }
}
