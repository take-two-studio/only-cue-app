import Foundation

/// What LTC was started for. Hearing of the same again, as from SwiftUI after the start
/// that led to it, must not start it again.
struct LTCSession: Equatable {
    let item: ObjectIdentifier
    let clipID: MediaItem.ID
    let routing: LTCRoutingSettings
    let timecodeSettings: ProjectTimecodeSettings
}
