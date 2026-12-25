import Combine
import SwiftUI

/// The Cue menu's commands on the selected cues. They belong to the window, not
/// to the cue list, because the cue list may not be on screen (#874).
@MainActor
struct SelectedCueActions {

    enum Action: CaseIterable {
        case nudgeBack, nudgeForward, snapToPlayhead, snapToBeat, snapToBar, duplicateAtPlayhead

        var notification: Notification.Name {
            switch self {
            case .nudgeBack: .nudgeSelectedCueBack
            case .nudgeForward: .nudgeSelectedCueForward
            case .snapToPlayhead: .snapSelectedCueToPlayhead
            case .snapToBeat: .snapSelectedCuesToBeat
            case .snapToBar: .snapSelectedCuesToBar
            case .duplicateAtPlayhead: .duplicateSelectedCueAtPlayhead
            }
        }
    }

    static let nudgeStep: TimeInterval = 1.0 / 30.0

    let document: CueListDocument
    let selection: Set<Cue.ID>
    let playhead: TimeInterval
    let undoManager: UndoManager?

    func perform(_ action: Action) {
        switch action {
        case .nudgeBack: nudge(by: -Self.nudgeStep)
        case .nudgeForward: nudge(by: Self.nudgeStep)
        case .snapToPlayhead:
            CueCommands.snapCues(selection, to: playhead, document: document, undoManager: undoManager)
        case .snapToBeat:
            CueCommands.snapCues(
                selection, toBeatIn: tempoGrid, itemDuration: duration, document: document, undoManager: undoManager
            )
        case .snapToBar:
            CueCommands.snapCues(
                selection, toBarIn: tempoGrid, itemDuration: duration, document: document, undoManager: undoManager
            )
        case .duplicateAtPlayhead:
            guard selection.count == 1, let id = selection.first else { return }
            CueCommands.duplicateAtPlayhead(cueId: id, time: playhead, document: document, undoManager: undoManager)
        }
    }

    private func nudge(by step: TimeInterval) {
        CueCommands.nudgeCues(selection, by: step, document: document, undoManager: undoManager)
    }

    private var duration: TimeInterval { document.model.activeItem?.media.duration ?? 0 }

    private var tempoGrid: DerivedTempoGrid {
        DerivedTempoGrid.from(cues: document.model.activeItem?.cues ?? [])
    }
}

extension View {

    /// Runs the Cue menu's commands on the window's selected cues. Cues are only
    /// editable in Cue mode (ADR-023), so the other modes ignore them.
    func selectedCueActions(for view: DocumentView) -> some View {
        let requests = Publishers.MergeMany(SelectedCueActions.Action.allCases.map { action in
            NotificationCenter.default.publisher(for: action.notification).map { _ in action }
        })
        return onReceive(requests) { action in
            guard view.editorMode == .cue else { return }
            SelectedCueActions(
                document: view.document,
                selection: view.cueSelection,
                playhead: view.engine.currentTime,
                undoManager: view.undoManager
            ).perform(action)
        }
    }
}

extension Notification.Name {
    static let snapSelectedCueToPlayhead = Notification.Name("OnlyCue.snapSelectedCueToPlayhead")
    static let nudgeSelectedCueBack = Notification.Name("OnlyCue.nudgeSelectedCueBack")
    static let nudgeSelectedCueForward = Notification.Name("OnlyCue.nudgeSelectedCueForward")
    static let duplicateSelectedCueAtPlayhead = Notification.Name("OnlyCue.duplicateSelectedCueAtPlayhead")
}
