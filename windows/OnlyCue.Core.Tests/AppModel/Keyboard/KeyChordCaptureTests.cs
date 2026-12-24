using OnlyCue.Core.AppModel.Keyboard;

namespace OnlyCue.Core.Tests.AppModel.Keyboard;

/// <summary>
/// Ports <c>OnlyCueTests/KeyChordCaptureTests.swift</c>: the pure mapping the
/// Settings → Keyboard editor uses to turn a captured key event into a stored
/// chord. SwiftUI's <c>KeyEquivalent</c> becomes either a character
/// (<see cref="KeyChord.From"/>) or a Win32 virtual-key code
/// (<see cref="KeyChord.FromVirtualKey"/>), which is what WinUI's
/// <c>KeyRoutedEventArgs.Key</c> carries.
/// </summary>
public sealed class KeyChordCaptureTests
{
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkSpace = 0x20;
    private const int VkEscape = 0x1B;

    [Fact]
    public void From_PrintableKey_KeepsCharAndModifiers()
    {
        Assert.Equal(
            new KeyChord("e", KeyModifiers.Command | KeyModifiers.Shift),
            KeyChord.From("e", KeyModifiers.Command | KeyModifiers.Shift));
        Assert.Equal(new KeyChord("5"), KeyChord.From("5", KeyModifiers.None));
        Assert.Equal(
            new KeyChord("=", KeyModifiers.Command | KeyModifiers.Option),
            KeyChord.From("=", KeyModifiers.Command | KeyModifiers.Option));
    }

    [Fact]
    public void From_LetterKey_IsLowercased_CaseCarriedByShift()
    {
        Assert.Equal(new KeyChord("e", KeyModifiers.Shift), KeyChord.From("E", KeyModifiers.Shift));
    }

    [Fact]
    public void From_SpecialKeys_UseReservedNames()
    {
        Assert.Equal(new KeyChord("leftArrow", KeyModifiers.Option), KeyChord.FromVirtualKey(VkLeft, KeyModifiers.Option));
        Assert.Equal(new KeyChord("space"), KeyChord.FromVirtualKey(VkSpace, KeyModifiers.None));
        Assert.Equal(new KeyChord("escape"), KeyChord.FromVirtualKey(VkEscape, KeyModifiers.None));
    }

    [Fact]
    public void From_IgnoresAmbientModifiersWeDontModel()
    {
        // WinUI VirtualKeyModifiers: Control = 1, Menu = 2, Shift = 4, Windows = 8.
        // Any other bit (a future flag, a lock key) must not leak into the chord.
        const int control = 1;
        const int unmodelled = 0x10 | 0x20;
        Assert.Equal(
            new KeyChord("a", KeyModifiers.Command),
            KeyChord.FromWindowsKey(0x41, control | unmodelled));
    }

    [Fact]
    public void From_UnbindableFunctionKey_IsNull()
    {
        // A private-use scalar with no printable character can't be bound…
        Assert.Null(KeyChord.From("", KeyModifiers.None));
        // …and neither can a function key the table does not model (F1).
        Assert.Null(KeyChord.FromVirtualKey(0x70, KeyModifiers.None));
    }

    [Fact]
    public void From_RoundTripsThroughWindowsAccelerator()
    {
        var chord = KeyChord.FromVirtualKey(VkLeft, KeyModifiers.Option);
        Assert.NotNull(chord);
        // Menu (Alt) = 2.
        Assert.Equal(new WindowsAccelerator(VkLeft, 2), chord.ToWindowsAccelerator());
    }

    [Fact]
    public void SpecialKeyName()
    {
        Assert.Equal("rightArrow", KeyChord.SpecialKeyName(VkRight));
        Assert.Equal("escape", KeyChord.SpecialKeyName(VkEscape));
        Assert.Null(KeyChord.SpecialKeyName(0x41)); // 'A'
        Assert.Null(KeyChord.SpecialKeyName(0x31)); // '1'
    }

    [Fact]
    public void ModifiersFromWindows_MapsCtrlToCommandAndAltToOption()
    {
        // Spec W5: ⌘ → Ctrl, ⌥ → Alt, ⇧ stays.
        Assert.Equal(KeyModifiers.Command, KeyChord.ModifiersFromWindows(1));
        Assert.Equal(KeyModifiers.Option, KeyChord.ModifiersFromWindows(2));
        Assert.Equal(KeyModifiers.Shift, KeyChord.ModifiersFromWindows(4));
        Assert.Equal(KeyModifiers.Control, KeyChord.ModifiersFromWindows(8));
        Assert.Equal(KeyModifiers.Command | KeyModifiers.Shift, KeyChord.ModifiersFromWindows(5));
    }
}
