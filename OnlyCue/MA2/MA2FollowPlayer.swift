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
    /// player, and reports a missing file itself.
    typealias Load = (_ isWanted: @escaping @MainActor () -> Bool) async -> Void

    private struct Connection {
        let document: CueListDocument
        let engine: PlayerEngine
        let load: Load
    }

    private struct Jump {
        let itemID: MediaItem.ID
        var time: TimeInterval
        var isLoading: Bool
    }

    private var connection: Connection?
    /// The jump in progress. Until it lands, the player still reports where it was.
    private var jump: Jump?
    /// Bumped to call off a jump, or every load that started before one.
    private var generation = 0
    /// Loads the window started and has not finished.
    private var windowLoads = 0
    /// The song a jump is loading itself, so the window must not.
    private var songLoadedByJump: MediaItem.ID?
    /// Where the last jump landed, until playback is seen to go on from there.
    private var landing: TimeInterval?

    func connect(document: CueListDocument, engine: PlayerEngine, load: @escaping Load) {
        connection = Connection(document: document, engine: engine, load: load)
    }

    func disconnect() {
        cancel()
        connection = nil
    }

    /// Calls off a jump still in progress.
    func cancel() {
        guard jump != nil else { return }
        generation += 1
        jump = nil
        landing = nil
    }

    /// Acts on a console message. `nil` when no document is connected.
    func follow(_ message: MSCMessage) -> MA2FollowDecision? {
        guard let connection else { return nil }
        let (model, engine) = (connection.document.model, connection.engine)
        let decision = MA2FollowDecision.decide(message, in: .init(
            items: model.items,
            activeItemID: jump?.itemID ?? model.activeItemID,
            isPlaying: jump != nil || engine.isPlaying,
            position: jump?.time ?? engine.currentTime,
            framerate: model.timecodeSettings.framerate
        ))
        if case .seekAndPlay(let itemID, let time) = decision {
            start(Jump(itemID: itemID, time: time, isLoading: false), on: connection)
        }
        return decision
    }

    // MARK: - The window's own loads

    /// Loads the song that just became active, unless a jump is doing that.
    func reload(_ itemID: MediaItem.ID?, load: Load) async {
        let isLoadedByJump = itemID != nil && itemID == songLoadedByJump
        songLoadedByJump = nil
        if !isLoadedByJump { _ = await loadForWindow(load) }
    }

    /// Runs a load the user or the playback mode asked for, which replaces a jump.
    /// Returns false if a later jump replaced it in turn.
    func loadForWindow(_ load: Load) async -> Bool {
        cancel()
        windowLoads += 1
        defer { windowLoads -= 1 }
        let current = generation
        await load { self.generation == current }
        return generation == current
    }

    // MARK: - Pause at each cue

    /// Where playback came from when the position moves from `old` to `new`. A
    /// jump passes over cues without playing them, so it counts from its landing.
    func crossingStart(from old: TimeInterval, to new: TimeInterval) -> TimeInterval {
        guard let landing, new >= landing else { return old }
        self.landing = nil
        return max(old, landing)
    }

    // MARK: - Jumping

    private func start(_ new: Jump, on connection: Connection) {
        let (document, engine) = (connection.document, connection.engine)
        let isActive = document.model.activeItemID == new.itemID
        if let jump, jump.isLoading, jump.itemID == new.itemID, isActive {
            self.jump?.time = new.time
            return
        }
        generation += 1
        landing = nil
        let current = generation
        let needsLoad = !isActive || engine.loadedClipID != new.itemID || windowLoads > 0 || jump?.isLoading == true
        jump = Jump(itemID: new.itemID, time: new.time, isLoading: needsLoad)
        if needsLoad {
            // A playing player starts a new item at once, from zero.
            engine.pause()
            songLoadedByJump = new.itemID
            CueCommands.setActiveItem(id: new.itemID, in: document)
        }
        Task {
            if needsLoad {
                await connection.load { self.generation == current }
                guard generation == current else { return }
                guard engine.loadedClipID == new.itemID, document.model.activeItemID == new.itemID else {
                    jump = nil
                    return
                }
                jump?.isLoading = false
            }
            guard generation == current, let time = jump?.time else { return }
            landing = time
            await engine.seek(to: time)
            guard generation == current else { return }
            jump = nil
            engine.play()
        }
    }
}
