import Foundation

/// Wording for the edit sheet's LTC section: channel names and the status line.
/// Pure, so each case is testable without standing up the sheet (#864).
enum LTCDetectionLabel {

    /// "Left" / "Right" for a stereo file, a 1-based number for anything else.
    static func channelName(_ channel: Int, channelCount: Int) -> String {
        switch (channelCount, channel) {
        case (2, 0): return String(localized: "Left")
        case (2, 1): return String(localized: "Right")
        default: return String(localized: "Channel \(channel + 1)")
        }
    }

    /// Names what Auto actually found, so the user can accept it or override it
    /// from the same list without first reading the status line.
    static func auto(detected channel: Int?, channelCount: Int) -> String {
        guard let channel else { return String(localized: "Auto") }
        return String(localized: "Auto (detected: \(channelName(channel, channelCount: channelCount)))")
    }

    /// - Parameter filteredChannel: what `LTCChannelFilter` resolved, or `nil`
    ///   when the clip plays its original source audio. The line only says
    ///   "filtered" when that is true.
    /// - Parameter couldNotRead: the scan failed before it could look for LTC, so
    ///   "Not found" would claim something nobody checked (#868).
    static func status(
        track: StripedTimecodeTrack?,
        isRemembered: Bool,
        selection: LTCChannelSelection,
        filteredChannel: Int?,
        channelCount: Int,
        couldNotRead: Bool = false
    ) -> String {
        if let track {
            return decoded(track, isRemembered: isRemembered, channelCount: channelCount)
        }
        if couldNotRead, selection != .none { return String(localized: "Could not read the audio") }
        switch selection {
        case .auto:
            return String(localized: "Not found")
        case .none:
            return String(localized: "No LTC")
        case .channel:
            guard let filteredChannel else { return String(localized: "No readable timecode") }
            return undecodable(filteredChannel, channelCount: channelCount)
        }
    }

    private static func decoded(
        _ track: StripedTimecodeTrack, isRemembered: Bool, channelCount: Int
    ) -> String {
        let name = channelName(track.ltcChannel, channelCount: channelCount)
        let timecode = track.timecode(atPlaybackSeconds: track.anchorPlaybackSeconds).displayString
        let line = isRemembered
            ? String(localized: "Remembered · \(name) · \(timecode)")
            : String(localized: "Detected · \(name) · \(timecode)")
        // Present only once the full-file pass has measured something. A range
        // visibly shorter than the media is also how a truncated/discontinuous
        // stripe announces itself (#793).
        guard let extent = LTCExtentLabel.text(validFrom: track.validFrom, validUntil: track.validUntil) else {
            return line
        }
        return "\(line) · \(extent)"
    }

    /// Whole sentences rather than a channel name spliced into one: "Left" is a
    /// menu row, "Left channel" is what reads correctly here.
    private static func undecodable(_ channel: Int, channelCount: Int) -> String {
        switch (channelCount, channel) {
        case (2, 0): return String(localized: "Left channel filtered · no readable timecode")
        case (2, 1): return String(localized: "Right channel filtered · no readable timecode")
        default: return String(localized: "Channel \(channel + 1) filtered · no readable timecode")
        }
    }
}
