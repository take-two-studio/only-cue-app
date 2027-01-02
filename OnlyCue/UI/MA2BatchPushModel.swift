import SwiftUI

/// "Send to grandMA2…" batch sheet (#765): pick any subset of the project's songs, give each
/// a unique sequence slot and an optional executor, apply one global cue-type filter, then
/// push them over one console session. Unnumbered cues are auto-filled (#763) and executors
/// are optional (#764). Replaces the single-song `MA2PushSheet`.
@MainActor
@Observable
final class MA2BatchPushModel: Identifiable {

    nonisolated let id = UUID()

    struct SongInput {
        let itemID: MediaItem.ID
        let name: String
        let cues: [Cue]
        let saved: MA2PushTarget?
    }

    struct Row: Identifiable {
        let itemID: MediaItem.ID
        let name: String
        let cues: [Cue]
        let saved: MA2PushTarget?
        var isSelected: Bool
        var slotText: String
        var executorText: String
        /// The usable part of a typed name; `nil` for the default.
        private(set) var typedMAName: String?
        var id: MediaItem.ID { itemID }

        init(song: SongInput, isSelected: Bool, slot: Int) {
            itemID = song.itemID
            name = song.name
            cues = song.cues
            saved = song.saved
            self.isSelected = isSelected
            slotText = String(slot)
            executorText = MA2ExecutorField.text(page: song.saved?.executorPage, number: song.saved?.executorNumber)
            typedMAName = MA2Name.typed(song.saved?.sequenceName, songName: song.name, slot: slot)
        }

        /// 0 when the field holds no number, which blocks the push.
        var slot: Int { Int(slotText) ?? 0 }

        /// The sequence name that will be sent (#954): reads back what is left of the
        /// typed text.
        var maName: String {
            get { typedMAName ?? MA2Name.sanitize(name, fallbackSlot: slot) }
            set { typedMAName = MA2Name.typed(newValue, songName: name, slot: slot) }
        }

        var cueCount: Int { cues.count }
        var unnumberedCount: Int { cues.filter { $0.cueNumber == nil }.count }
    }

    var rows: [Row]
    var includedTypeIDs: Set<UUID>
    var runner: MA2BatchPushRunner?
    /// The pre-checked song the sheet scrolls into view on open (#765).
    let scrollTarget: MediaItem.ID?

    init(songs: [SongInput], activeItemID: MediaItem.ID?, preselect: MediaItem.ID?) {
        var usedSlots = Set(songs.compactMap { $0.saved?.sequenceSlot })
        var nextSlot = 1
        func allocateSlot() -> Int {
            while usedSlots.contains(nextSlot) { nextSlot += 1 }
            usedSlots.insert(nextSlot)
            return nextSlot
        }
        let checked = preselect ?? activeItemID
        scrollTarget = checked
        rows = songs.map { song in
            Row(song: song, isSelected: song.itemID == checked, slot: song.saved?.sequenceSlot ?? allocateSlot())
        }
        includedTypeIDs = []
    }

    var selectedRows: [Row] { rows.filter(\.isSelected) }

    func target(for row: Row) -> MA2PushTarget {
        MA2PushTarget(
            sequenceSlot: row.slot,
            timecodeSlot: row.saved?.timecodeSlot ?? 1,
            executorPage: MA2ExecutorField.parse(row.executorText)?.page,
            executorNumber: MA2ExecutorField.parse(row.executorText)?.number,
            timecodeCommand: row.saved?.timecodeCommand ?? .goto,
            includedTypeIDs: includedTypeIDs,
            sequenceName: row.typedMAName
        )
    }

    var preflight: MA2BatchPreflight.Result {
        MA2BatchPreflight.validate(selectedRows.map { row in
            MA2BatchPreflight.Song(
                itemID: row.itemID,
                cues: row.cues,
                includedTypeIDs: includedTypeIDs,
                target: target(for: row)
            )
        })
    }

    /// Every selected song must have a structurally valid target and the batch pre-flight
    /// must be clear (all-or-nothing).
    var canPush: Bool {
        !selectedRows.isEmpty
            && selectedRows.allSatisfy { target(for: $0).isValid }
            && preflight.isClear
    }
}

// MARK: - Names

extension MA2BatchPushModel {

    /// Something about the names to tell the user (#954). It never blocks the push.
    enum NameIssue: Equatable {
        case sharedName(maName: String, songCount: Int)
        case noUsableName(song: String, maName: String)
        /// Cues with a name of which nothing can be sent.
        case unnamedCues(song: String, cueCount: Int)
        /// Cues with notes of which nothing can be sent.
        case unsentNotes(song: String, cueCount: Int)

        var message: String {
            switch self {
            case let .sharedName(maName, songCount):
                return String(localized: "\(songCount) songs will be sent with the same name, “\(maName)”.")
            case let .noUsableName(song, maName):
                return String(localized: "“\(song)” has no characters that grandMA2 can show. It will be sent as “\(maName)”.")
            case let .unnamedCues(song, cueCount):
                return String(localized: """
                    “\(song)” has cue names that grandMA2 cannot show (\(cueCount)). \
                    The console will show only their numbers.
                    """)
            case let .unsentNotes(song, cueCount):
                return String(localized: "“\(song)” has notes that grandMA2 cannot show (\(cueCount)). They will not be sent.")
            }
        }
    }

    var nameIssues: [NameIssue] {
        let selected = selectedRows
        let names = selected.map(\.maName)
        var reported: Set<String> = []
        let shared = names.compactMap { name -> NameIssue? in
            let count = names.filter { $0 == name }.count
            guard count > 1, reported.insert(name).inserted else { return nil }
            return .sharedName(maName: name, songCount: count)
        }
        let fallbacks = selected
            .filter { $0.typedMAName == nil && MA2Name.fromSong($0.name) == nil }
            .map { NameIssue.noUsableName(song: $0.name, maName: $0.maName) }
        return shared + fallbacks + selected.flatMap(cueIssues)
    }

    private func cueIssues(_ row: Row) -> [NameIssue] {
        let cues = CueExportFilter.cues(row.cues, onlyTypeIDs: includedTypeIDs)
        let unnamed = cues.filter { !$0.name.isBlank && MA2Name.cueText($0.name).isEmpty }.count
        let unsent = cues.filter { !$0.notes.isBlank && MA2Name.note($0.notes).isEmpty }.count
        return (unnamed > 0 ? [.unnamedCues(song: row.name, cueCount: unnamed)] : [])
            + (unsent > 0 ? [.unsentNotes(song: row.name, cueCount: unsent)] : [])
    }
}

private extension String {
    var isBlank: Bool { allSatisfy(\.isWhitespace) }
}
