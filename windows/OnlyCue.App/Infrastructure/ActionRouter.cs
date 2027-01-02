using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.Views;
using OnlyCue.Core.AppModel.Keyboard;
using Windows.System;
using Windows.UI.Core;

namespace OnlyCue.App.Infrastructure;

/// <summary>
/// Turns key presses into actions for one document window. Customizable
/// bindings come from the keymap (<c>KeymapStore</c>, macOS chords mapped per
/// spec W5); the fixed document chords (save, undo, modes…) are handled here,
/// as the macOS menu bar handles them.
/// </summary>
/// <remarks>
/// While a text field has focus, only chords with Ctrl reach the router — bare
/// keys (Space, arrows, digits, S) belong to the field (macOS #573
/// <c>InlineEditGate</c>), and so do Ctrl+Z/C/V/X/A, which the field owns.
/// </remarks>
public sealed class ActionRouter(DocumentWindow window, DocumentViewModel document, AppShell shell)
{
    private static readonly HashSet<VirtualKey> FieldOwnedCtrlKeys = [VirtualKey.Z, VirtualKey.Y, VirtualKey.C, VirtualKey.V, VirtualKey.X, VirtualKey.A];

    /// <summary>The last key that went to an open dialog or menu.</summary>
    private VirtualKey? _popupKey;

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    public static int CurrentModifiers()
    {
        var modifiers = VirtualKeyModifiers.None;
        if (IsDown(VirtualKey.Control))
        {
            modifiers |= VirtualKeyModifiers.Control;
        }

        if (IsDown(VirtualKey.Menu))
        {
            modifiers |= VirtualKeyModifiers.Menu;
        }

        if (IsDown(VirtualKey.Shift))
        {
            modifiers |= VirtualKeyModifiers.Shift;
        }

        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows))
        {
            modifiers |= VirtualKeyModifiers.Windows;
        }

        return (int)modifiers;
    }

    private static bool IsInside<T>(object? source)
    {
        var element = source as DependencyObject;
        while (element is not null and not T)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element is not null;
    }

    private static bool IsInTextField(object? source)
    {
        var element = source as DependencyObject;
        while (element is not null)
        {
            if (element is TextBox or PasswordBox or AutoSuggestBox or NumberBox)
            {
                return true;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    /// <summary>What the open menus, dialogs, drop-downs and tooltips of this window show.</summary>
    private IEnumerable<UIElement> OpenPopupContents() =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(window.Content.XamlRoot).Select(popup => popup.Child);

    /// <param name="isRepeat">The key is held down, and the keyboard repeats it.</param>
    public bool TryHandle(VirtualKey key, object? originalSource, bool isRepeat)
    {
        if (key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return false;
        }

        // A dialog has the keyboard: Return there must not be GO, nor Ctrl+Z change the document
        // behind it (#961). Another window keeps its shortcuts.
        if (OpenPopupContents().Any(content => content is ContentDialog))
        {
            _popupKey = key;
            return false;
        }

        var modifiers = (VirtualKeyModifiers)CurrentModifiers();
        var ctrl = modifiers.HasFlag(VirtualKeyModifiers.Control);
        var shift = modifiers.HasFlag(VirtualKeyModifiers.Shift);
        var alt = modifiers.HasFlag(VirtualKeyModifiers.Menu);
        var inField = IsInTextField(originalSource);
        if (inField && (!ctrl || FieldOwnedCtrlKeys.Contains(key)))
        {
            return false;
        }

        // Escape closes the menu or drop-down that is open; a tooltip does not count. It is also
        // Stop, which would send a running show back to the start (#920).
        if (key == VirtualKey.Escape && OpenPopupContents().Any(content => content is not ToolTip))
        {
            _popupKey = key;
            return false;
        }

        // Held since it closed a dialog or menu: a repeated Escape must not be Stop (#961).
        if (isRepeat && key == _popupKey)
        {
            return true;
        }

        _popupKey = null;

        if (HandleFixedChord(key, ctrl, shift, alt))
        {
            return true;
        }

        var chord = KeyChord.FromWindowsKey((int)key, (int)modifiers);
        if (chord is null || !shell.Keymap.Keymap.Bindings.Any(pair => pair.Value == chord))
        {
            return HandleUnboundKey(key, ctrl || shift || alt, isRepeat, originalSource); // no chord: F1 and Delete cannot be bound
        }

        var action = shell.Keymap.Keymap.Bindings.First(pair => pair.Value == chord).Key;

        // Return is GO only in Show mode; elsewhere it belongs to the focused control.
        if (action == KeymapAction.Go && !document.IsShowMode)
        {
            return false;
        }

        _ = document.PerformAsync(action);
        return true;
    }

    /// <summary>Document-window chords that are not user-rebindable on macOS
    /// either (they live in the standard File/Edit/View menus).</summary>
    private bool HandleFixedChord(VirtualKey key, bool ctrl, bool shift, bool alt)
    {
        if (!ctrl)
        {
            return false;
        }

        switch (key)
        {
            case VirtualKey.S when shift:
                _ = document.SaveAsAsync();
                return true;
            case VirtualKey.S when !alt:
                _ = document.SaveAsync();
                return true;
            case VirtualKey.N when shift:
                _ = shell.NewFromTemplateAsync();
                return true;
            case VirtualKey.N:
                shell.NewDocument();
                return true;
            case VirtualKey.O when shift:
                _ = shell.OpenAsync();
                return true;
            case VirtualKey.W:
                window.Close();
                return true;
            case VirtualKey.Z when shift:
            case VirtualKey.Y:
                document.RedoCommand.Execute(null);
                return true;
            case VirtualKey.Z:
                document.UndoCommand.Execute(null);
                return true;
            case VirtualKey.Number1:
                document.EditorMode = EditorModeKind.Cue;
                return true;
            case VirtualKey.Number2:
                document.EditorMode = EditorModeKind.Lyric;
                return true;
            case VirtualKey.Number3:
                document.EditorMode = EditorModeKind.Show;
                return true;
            case (VirtualKey)188: // Ctrl+, — Settings (macOS ⌘,)
                shell.ShowSettings();
                return true;
            case VirtualKey.I when alt:
                document.IsInspectorVisible = !document.IsInspectorVisible;
                return true;
            case VirtualKey.M when alt:
                shell.ToggleMiniPlayer(window);
                return true;
            case VirtualKey.A when !shift:
                document.CueList.SetSelection(document.CueList.Rows.Select(row => row.Id));
                document.Waveform.RefreshMarkers();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Keys with fixed meaning outside the keymap: Delete removes the
    /// selected cues; F1 shows the shortcuts; T stamps the next lyric line in Lyric mode.</summary>
    private bool HandleUnboundKey(VirtualKey key, bool hasModifier, bool isRepeat, object? originalSource)
    {
        if (hasModifier || OpenPopupContents().Any(content => content is not ToolTip))
        {
            return false;
        }

        switch (key)
        {
            // Not for a song that is selected in the media list, nor for a marker that is dragged.
            case VirtualKey.Delete or VirtualKey.Back when !IsInside<MediaLibraryPane>(originalSource) && !IsDown(VirtualKey.LeftButton):
                document.DeleteSelectedCuesCommand.Execute(null);
                return true;
            case VirtualKey.F1 when !isRepeat && !WinUiDialogService.IsDialogOpen: // else a second list would wait for the first
                document.RequestSheet(SheetKind.ShortcutReference);
                return true;
            case VirtualKey.T when document.IsLyricMode:
                document.StampLyricAtPlayhead();
                return true;
            default:
                return false;
        }
    }

    public DocumentWindow Window => window;

    public void CloseWindow() => window.Close();

    public void OnTick(double time)
    {
    }
}
