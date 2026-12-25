import SwiftUI

/// The footer of a cue list or lyrics module that the editor mode has made
/// read-only: a lock and the mode's name (Figma `318:1608`).
struct ReadOnlyFooter: View {

    let mode: EditorMode

    var body: some View {
        HStack(spacing: DS.Space.xs) {
            Image(systemName: "lock.fill")
            switch mode {
            case .cue: Text("Read-only — Cue Mode")
            case .lyric: Text("Read-only — Lyric Mode")
            case .show: Text("Read-only — Show Mode")
            }
        }
        .font(DS.Text.label)
        .foregroundStyle(DS.Color.textTertiary)
        .frame(maxWidth: .infinity)
        .padding(.horizontal, CueListLayout.rowHorizontalPadding)
        .padding(.vertical, DS.Space.sm)
        .accessibilityIdentifier("readOnlyFooter")
    }
}
