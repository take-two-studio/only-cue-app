import AppKit
import SwiftUI

/// Invisible keyboard-shortcut hosts for `DocumentView`. Split into their own
/// file so the main `DocumentView` body stays under the SwiftLint
/// `file_length` cap. These render nothing (0×0, opacity 0) — they exist only
/// to register window-level keyboard shortcuts, and are mounted via the main
/// view's `.background` so they never affect layout.
extension DocumentView {

    var transportShortcuts: some View {
        ZStack {
            Button("Play/Pause") { engine.toggle() }
                .keyboardShortcut(shortcut(.playPause))
            Button("Back 1s") { jump(by: -1) }
                .keyboardShortcut(shortcut(.jumpBack))
            Button("Forward 1s") { jump(by: 1) }
                .keyboardShortcut(shortcut(.jumpForward))
            Button("Add Cue") { addCueAtPlayhead() }
                .keyboardShortcut(shortcut(.addCue))
                // No media, or Show mode is read-only — no cue creation (#592).
                .disabled(!canCreateCue)
        }
        .frame(width: 0, height: 0)
        .opacity(0)
        .accessibilityHidden(true)
        // While an inline cue field is being edited, the bare left/right arrows
        // (jumpBack/jumpForward) must move the text caret, not seek (#573).
        .disabled(isEditingCueField)
    }

    /// Stop, and the Show-mode GO (#645), which walks to the next cue and plays. Outside
    /// Show mode the key of GO, Return, belongs to the focused control (#919).
    var stopAndGoShortcuts: some View {
        ZStack {
            Button("Stop") { unlessHeld { stopPlayback() } }
                .keyboardShortcut(shortcut(.stop))
                // Escape closes the popover.
                .disabled(isPopoverOpen && keymapStore.keymap.chord(for: .stop) == KeyChord(key: "escape"))
            Button("Go") { unlessHeld { performGo() } }
                .keyboardShortcut(shortcut(.go))
                .disabled(editorMode != .show)
        }
        .frame(width: 0, height: 0)
        .opacity(0)
        .accessibilityHidden(true)
        // Escape first closes a sheet or cancels an inline edit. SwiftUI offers a key that a
        // sheet or the Settings window does not use to this window as well.
        .disabled(document.model.activeItem == nil || isEditingCueField || !isMainWindowKey)
    }

    /// A key that is still held after it closed a sheet must not also stop the show or
    /// start the next cue.
    private func unlessHeld(_ action: () -> Void) {
        if let event = NSApp.currentEvent, event.type == .keyDown, event.isARepeat { return }
        action()
    }

    var digitShortcuts: some View {
        ZStack {
            ForEach(0...9, id: \.self) { digit in
                Button("Cue Type \(digit)") { triggerHotkey(digit) }
                    .keyboardShortcut(shortcut(KeymapAction.addCueOfType(digit) ?? .addCueOfType0))
            }
        }
        .frame(width: 0, height: 0)
        .opacity(0)
        .accessibilityHidden(true)
        // Digit add-cue-of-type: no media, or Show mode is read-only (#592).
        .disabled(!canCreateCue)
    }

    /// Delete removes the selected cues (#852). It belongs to the window, not to
    /// the cue list: clicking a row or a marker never focuses that list, and
    /// focusing it would let its type-select eat the digit hotkeys (#750).
    var deleteCuesShortcut: some View {
        ZStack {
            Button("Delete") { deleteSelectedCues() }
                .keyboardShortcut(.delete, modifiers: [])
                // The one Delete key the keymap can hold; the user's choice wins.
                .disabled(keymapStore.keymap.isBound(KeyChord(key: "delete")))
            Button("Delete") { deleteSelectedCues() }
                .keyboardShortcut(.deleteForward, modifiers: [])
        }
        .frame(width: 0, height: 0)
        .opacity(0)
        .accessibilityHidden(true)
        // While disabled the key goes to the text field being edited.
        .disabled(!editorMode.cueMarkersEditable || cueSelection.isEmpty || isEditingCueField)
    }

    private func deleteSelectedCues() {
        // A marker must not disappear from under the drag that is moving it.
        guard NSEvent.pressedMouseButtons == 0 else { return }
        CueCommands.delete(cueSelection, document: document, undoManager: undoManager)
        cueSelection = []
    }
}
