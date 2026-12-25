import SwiftUI

/// The active clip's name above the playhead clock. Its own pane so the clock can
/// be on screen without the cue list (#874).
struct PlayheadClockPane: View {

    @ObservedObject var document: CueListDocument
    let engine: PlayerEngine

    var body: some View {
        GeometryReader { proxy in
            VStack(spacing: 0) {
                ActiveMediaNameHeader(name: document.model.activeItem?.resolvedName)
                PlayheadClockHeader(engine: engine, fontSize: PlayheadClockHeader.fontSize(fitting: proxy.size))
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(DS.Color.panel)
    }
}
