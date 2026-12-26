import Observation

/// Which open document grandMA2 drives (Follow MA2, #898). At most one: the
/// receiver is shared by every window, and two songs starting on one Go is never
/// wanted. Not saved, so nothing moves until the user turns it on.
@MainActor
@Observable
final class MA2FollowCoordinator {

    static let shared = MA2FollowCoordinator()

    private var follower: MA2FollowPlayer?

    func isFollowing(_ player: MA2FollowPlayer) -> Bool {
        follower === player
    }

    func toggle(_ player: MA2FollowPlayer) {
        let wasFollowing = isFollowing(player)
        follower?.cancel()
        follower = wasFollowing ? nil : player
    }

    /// Does nothing when another document follows.
    func stop(_ player: MA2FollowPlayer) {
        if isFollowing(player) { toggle(player) }
    }

    /// Stops following when messages can no longer arrive, so that nothing moves
    /// again by itself once they can.
    func receiverChanged(to status: MSCReceiver.Status) {
        if case .listening = status { return }
        if let follower { stop(follower) }
    }

    /// `nil` when no document follows.
    func receive(_ message: MSCMessage) -> MA2FollowDecision? {
        follower?.follow(message)
    }
}
