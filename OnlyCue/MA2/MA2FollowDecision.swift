import Foundation

enum MA2FollowDecision: Equatable {
    case seekAndPlay(itemID: MediaItem.ID, time: TimeInterval)
    case ignore(IgnoreReason)

    enum IgnoreReason: String, Equatable, CaseIterable {
        case notGo, noExecutor, noSong, ambiguousSong, noCue, echo
    }

    struct Context {
        var items: [MediaItem]
        var activeItemID: MediaItem.ID?
        var isPlaying: Bool
        var position: TimeInterval
        var framerate: SMPTEFramerate
    }

    static let echoWindow: TimeInterval = 0.5

    static func decide(_ message: MSCMessage, in context: Context) -> Self { .ignore(.notGo) }
}
