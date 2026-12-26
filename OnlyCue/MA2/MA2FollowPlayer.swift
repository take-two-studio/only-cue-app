import Foundation

/// Moves one document's player to the cue the console executed (Follow MA2,
/// #898). One per document window; `MA2FollowCoordinator` picks which one the
/// console drives.
///
/// It also stands between the window and its song loads. Every change of the
/// active song makes SwiftUI load it, and such a load finishing after a jump
/// would put playback back at zero.
@MainActor
final class MA2FollowPlayer {

    /// Loads the document's active song. Asks `isWanted` before touching the
    /// player. Reports a missing file to the user itself, and returns false.
    typealias Load = @MainActor (_ isWanted: @escaping @MainActor () -> Bool) async -> Bool

    private struct Connection {
        let document: CueListDocument
        let engine: PlayerEngine
        let load: Load
    }

    private struct Jump {
        let itemID: MediaItem.ID
        var isLoading: Bool
    }

    private struct Landing {
        let time: TimeInterval
        var expiry = Date.distantFuture
    }

    private struct Moment {
        let itemID: MediaItem.ID
        let time: TimeInterval
        let date = Date.now

        var isRecent: Bool { Date.now.timeIntervalSince(date) <= MA2FollowDecision.echoWindow }
    }

    private var connection: Connection?
    /// The jump in progress, to `engine.heldPosition`.
    private var jump: Jump?
    /// Bumped to drop every load that started before.
    private var generation = 0
    /// Loads the window started and has not finished.
    private var windowLoads = 0
    /// The song a jump is loading itself, so the window must not.
    private var songLoadedByJump: MediaItem.ID?
    /// Where the last jump landed, for a moment after it.
    private var landing: Landing?
    /// The latest position seen while playing, and the one playback last left by
    /// moving elsewhere. The console may still answer for either.
    private var lastPlayed: Moment?
    private var lastLeft: Moment?

    func connect(document: CueListDocument, engine: PlayerEngine, load: @escaping Load) {
        connection = Connection(document: document, engine: engine, load: load)
    }

    func disconnect() {
        generation += 1
        callOff()
        connection = nil
    }

    /// Calls off a jump still in progress, unless the operator has moved it or
    /// pressed Play since: then it ends as they left it.
    func cancel() {
        if connection?.engine.isHoldTakenOver != true { callOff() }
    }

    /// A song switch goes on, so that the player holds the song on screen.
    private func callOff() {
        guard jump != nil else { return }
        jump = nil
        landing = nil
        connection?.engine.cancelHold()
    }

    /// Acts on a console message. `nil` when no document is connected.
    func follow(_ message: MSCMessage) -> MA2FollowDecision? {
        guard let connection else { return nil }
        let (model, engine) = (connection.document.model, connection.engine)
        // While the window loads a song, the player still plays the one before.
        let isPlaying = engine.isPlaying && engine.loadedClipID == model.activeItemID
        let decision = decide(
            message,
            in: model,
            activeItemID: jump?.itemID ?? model.activeItemID,
            isPlaying: jump == nil ? isPlaying : engine.playsWhenReleased,
            position: engine.heldPosition ?? engine.currentTime
        )
        guard case .seekAndPlay(let itemID, let time) = decision else { return decision }
        if isLateEcho(message, in: model) { return .ignore(.echo) }
        start(itemID, at: time, on: connection)
        return decision
    }

    /// Whether the console is answering for a cue that playback passed just before
    /// it paused or moved away.
    private func isLateEcho(_ message: MSCMessage, in model: ProjectModel) -> Bool {
        [lastPlayed, lastLeft].compactMap { $0 }.filter(\.isRecent).contains { moment in
            let decision = decide(message, in: model, activeItemID: moment.itemID, isPlaying: true, position: moment.time)
            return decision == .ignore(.echo)
        }
    }

    private func decide(
        _ message: MSCMessage,
        in model: ProjectModel,
        activeItemID: MediaItem.ID?,
        isPlaying: Bool,
        position: TimeInterval
    ) -> MA2FollowDecision {
        .decide(message, in: .init(
            items: model.items,
            activeItemID: activeItemID,
            isPlaying: isPlaying,
            position: position,
            framerate: model.timecodeSettings.framerate
        ))
    }

    // MARK: - The window's own loads

    /// Loads the song that just became active, unless a jump is doing that. Does
    /// nothing if another one has become active since, which gets its own call.
    func reload(_ itemID: MediaItem.ID?, load: Load) async {
        if let connection, connection.document.model.activeItemID != itemID { return }
        let isLoadedByJump = itemID != nil && itemID == songLoadedByJump
        songLoadedByJump = nil
        if !isLoadedByJump { await loadForWindow(load) }
    }

    /// Runs a load the user or the playback mode asked for, which replaces a jump.
    /// Returns false if it failed, or if a later jump replaced it in turn.
    @discardableResult
    func loadForWindow(_ load: Load) async -> Bool {
        if jump != nil {
            generation += 1
            callOff()
        }
        // SwiftUI may never ask for that song, if the active one changed back at once.
        songLoadedByJump = nil
        windowLoads += 1
        defer { windowLoads -= 1 }
        let current = generation
        let isLoaded = await load { self.generation == current }
        return isLoaded && generation == current
    }

    // MARK: - Watching playback

    /// Notes that the position moved from `old` to `new`, and returns where
    /// playback came from, for Pause at Each Cue. A jump passes over cues without
    /// playing them, so it counts from its landing.
    func playbackMoved(from old: TimeInterval, to new: TimeInterval) -> TimeInterval {
        if let engine = connection?.engine, let itemID = engine.loadedClipID {
            if let last = lastPlayed, last.itemID != itemID || abs(new - last.time) > MA2FollowDecision.echoWindow {
                lastLeft = last
                lastPlayed = nil
            }
            if engine.isPlaying { lastPlayed = Moment(itemID: itemID, time: new) }
        }
        // The old position plays on until the jump lands.
        if jump != nil { return new }
        // `AVPlayer` rounds the landing down by up to 1/600 s.
        guard let landing, landing.expiry > .now, new > landing.time - 0.01 else { return old }
        return max(old, landing.time)
    }

    // MARK: - Jumping

    private func start(_ itemID: MediaItem.ID, at time: TimeInterval, on connection: Connection) {
        let (document, engine) = (connection.document, connection.engine)
        let isActive = document.model.activeItemID == itemID
        if let jump, jump.isLoading, jump.itemID == itemID, isActive {
            engine.hold(at: time)
            return
        }
        generation += 1
        landing = nil
        let current = generation
        let needsLoad = !isActive || engine.loadedClipID != itemID || windowLoads > 0 || jump?.isLoading == true
        jump = Jump(itemID: itemID, isLoading: needsLoad)
        if needsLoad {
            // A playing player starts a new item at once, from zero.
            engine.pause()
        }
        // Plays at the landing, unless the operator pauses before that.
        let song = document.model.items.first { $0.id == itemID }
        engine.hold(at: time, newDuration: needsLoad ? song?.media.duration : nil)
        if needsLoad {
            songLoadedByJump = itemID
            CueCommands.setActiveItem(id: itemID, in: document)
        }
        Task {
            if needsLoad { _ = await connection.load { self.generation == current } }
            guard generation == current, jump != nil else { return }
            guard engine.loadedClipID == itemID, document.model.activeItemID == itemID else {
                callOff()
                return
            }
            jump?.isLoading = false
            // Again if the operator moves the landing during the seek.
            while let time = engine.heldPosition, time != landing?.time {
                landing = Landing(time: time)
                await engine.seek(to: time, isJump: true)
                guard generation == current, jump != nil else { return }
            }
            landing?.expiry = .now + 1
            jump = nil
            engine.release()
        }
    }
}
