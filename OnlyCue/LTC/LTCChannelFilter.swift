import Foundation

/// Which channel of a clip's audio to keep out of playback, the waveform and
/// the preview. Deliberately separate from the timecode track: naming a channel
/// filters it even when nothing can be decoded from it, because a file whose
/// LTC is unreadable still plays the tone (#864).
enum LTCChannelFilter {

    /// `nil` means filter nothing. `channelCount` is `nil` until the file has
    /// been probed; the named channel is trusted until then, so the tone is
    /// never let through while waiting. A mono file, or a channel the file does
    /// not have, is never filtered.
    static func excludedChannel(
        selection: LTCChannelSelection,
        track: StripedTimecodeTrack?,
        channelCount: Int?
    ) -> Int? {
        let channel: Int?
        switch selection {
        case .auto: channel = track?.ltcChannel
        case .channel(let named): channel = named
        case .none: channel = nil
        }
        guard let channel else { return nil }
        if let channelCount, channelCount <= 1 || channel >= channelCount { return nil }
        return channel
    }
}
