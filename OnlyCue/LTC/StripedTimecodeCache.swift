import Foundation

/// Remembers what a media file's LTC scan found, so switching between clips
/// doesn't re-read and re-decode audio that has already been examined.
///
/// Negative results are cached too, and that is the point: establishing that a
/// file has *no* LTC costs a full scan of every channel across both scan
/// windows — strictly more work than finding some — so a hits-only cache would
/// re-scan every ordinary music file on every clip switch (#712).
///
/// Keyed by `MediaItem.ID`, not by file URL: the id is stable for the life of
/// the document and needs no bookmark resolution to compute. The channel
/// selection is part of the key because the answer depends on it — otherwise a
/// slow scan for the old selection could land on the new one (#864). In-memory only —
/// the decoded timecode is derived from the media, never authored data, so
/// nothing here is persisted and no `.cuelist` schema is involved.
@MainActor
final class StripedTimecodeCache {

    static let shared = StripedTimecodeCache()

    private struct Key: Hashable {
        let id: MediaItem.ID
        let selection: LTCChannelSelection
    }

    /// Nested optional on purpose: the outer level is "have we looked?", the
    /// inner is "did we find anything?".
    private var entries: [Key: StripedTimecodeTrack?] = [:]

    /// The track for `id` under `selection`, decoding via `decode` only on the first ask.
    /// A `decode` that throws is not remembered: failing to read the audio says
    /// nothing about whether it carries LTC (#868).
    func track(
        for id: MediaItem.ID,
        selection: LTCChannelSelection,
        decode: () async throws -> StripedTimecodeTrack?
    ) async rethrows -> StripedTimecodeTrack? {
        let key = Key(id: id, selection: selection)
        if let cached = entries[key] { return cached }
        let decoded = try await decode()
        // A cancelled scan reports whatever it had reached, which is not an
        // answer about the file — remembering it would make an interrupted
        // clip switch permanently mislabel that file for the rest of the run.
        guard !Task.isCancelled else { return decoded }
        entries[key] = decoded
        return decoded
    }

    /// Replaces `id`'s cached answer outright. Used by the full-file pass
    /// (#793), which runs after `track(for:decode:)` has already cached the
    /// windowed result and needs to upgrade it in place — `invalidate` would
    /// instead cause the next ask to re-run the expensive scan.
    func store(_ track: StripedTimecodeTrack?, for id: MediaItem.ID, selection: LTCChannelSelection) {
        entries[Key(id: id, selection: selection)] = track
    }

    /// Forgets every scan of `id`, so the next ask re-reads the audio. Needed because
    /// the key is the item id, which survives a relink: the user can point the
    /// same item at a different file, and a remembered "no LTC" would otherwise
    /// outlive the file it was true of.
    func invalidate(_ id: MediaItem.ID) {
        entries = entries.filter { $0.key.id != id }
    }
}
