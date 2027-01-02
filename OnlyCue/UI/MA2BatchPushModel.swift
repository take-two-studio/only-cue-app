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
        var id: MediaItem.ID { itemID }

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
            let slot = song.saved?.sequenceSlot ?? allocateSlot()
            return Row(
                itemID: song.itemID,
                name: song.name,
                cues: song.cues,
                saved: song.saved,
                isSelected: song.itemID == checked,
                slotText: String(slot),
                executorText: MA2ExecutorField.text(page: song.saved?.executorPage, number: song.saved?.executorNumber)
            )
        }
        includedTypeIDs = []
    }

    var selectedRows: [Row] { rows.filter(\.isSelected) }

    func target(for row: Row) -> MA2PushTarget {
        MA2PushTarget(
            sequenceSlot: Int(row.slotText) ?? 0,
            timecodeSlot: row.saved?.timecodeSlot ?? 1,
            executorPage: MA2ExecutorField.parse(row.executorText)?.page,
            executorNumber: MA2ExecutorField.parse(row.executorText)?.number,
            timecodeCommand: row.saved?.timecodeCommand ?? .goto,
            includedTypeIDs: includedTypeIDs,
            sequenceName: row.saved?.sequenceName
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
