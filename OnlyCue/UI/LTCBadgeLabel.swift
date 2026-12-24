import Foundation

/// Pure formatter for the LTC-detected badge label.
///
/// Maps a zero-based audio channel index to a human-readable name:
/// - index 0 → "L" (left)
/// - index 1 → "R" (right)
/// - index >= 2 → "Ch \(index + 1)"
enum LTCBadgeLabel {

    /// Returns a display string naming the LTC channel and its muted state.
    ///
    /// Example output: `"R = LTC (muted) · 01:00:00:00"`
    ///
    /// - Parameters:
    ///   - channel: Zero-based index of the audio channel carrying LTC.
    ///   - startTimecode: The detected start timecode display string, or `nil`
    ///     when the channel is filtered but carries no readable timecode (#864).
    ///   - isFiltered: Whether the channel is actually kept out of playback.
    static func text(channel: Int, startTimecode: String?, isFiltered: Bool) -> String {
        let channelName: String
        switch channel {
        case 0:  channelName = "L"
        case 1:  channelName = "R"
        default: channelName = "Ch \(channel + 1)"
        }
        let name = isFiltered ? "\(channelName) = LTC (muted)" : "\(channelName) = LTC"
        guard let startTimecode else { return name }
        return "\(name) · \(startTimecode)"
    }
}
