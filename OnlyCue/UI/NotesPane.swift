import SwiftUI

/// The notes module: the notes of the cue at the playhead, large enough to read
/// from a distance.
struct NotesPane: View {

    let cue: Cue?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: DS.Space.sm) {
                if let cue {
                    Text(heading(for: cue))
                        .font(DS.Text.body)
                        .foregroundStyle(DS.Color.textSecondary)
                }
                Text(cue.flatMap { $0.notes.isEmpty ? nil : $0.notes } ?? String(localized: "No notes for this cue"))
                    .font(DS.Text.title)
                    .foregroundStyle(cue?.notes.isEmpty == false ? DS.Color.textPrimary : DS.Color.textTertiary)
                    .textSelection(.enabled)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(DS.Space.md)
        }
        .accessibilityIdentifier("notesPane")
    }

    private func heading(for cue: Cue) -> String {
        [cue.cueNumber.map(FadeTime.formatNumber), cue.name]
            .compactMap { $0 }
            .filter { !$0.isEmpty }
            .joined(separator: "  ")
    }
}
