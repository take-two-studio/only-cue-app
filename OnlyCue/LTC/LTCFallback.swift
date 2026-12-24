import Foundation

/// Resolves the LTC a consumer should use for a song (#754): the live detection
/// when it succeeds, otherwise the song's remembered value — unless the user's
/// channel selection contradicts it. The selection is authored and the
/// remembered track is derived, so a track remembered on another channel is
/// ignored rather than cleared: returning to Auto must bring it back (#864).
/// Pure, so the rule is unit-tested; the async detection + persistence sit in
/// `MediaImporter`.
enum LTCFallback {
    static func resolve(
        detected: StripedTimecodeTrack?,
        remembered: StripedTimecodeTrack?,
        selection: LTCChannelSelection
    ) -> StripedTimecodeTrack? {
        switch selection {
        case .auto: return detected ?? remembered
        case .channel(let named): return detected ?? (remembered?.ltcChannel == named ? remembered : nil)
        case .none: return nil
        }
    }
}
