import SwiftUI

/// The video module: the picture, or a note that the active item has none.
struct VideoPane: View {

    let engine: PlayerEngine
    let hasPicture: Bool

    var body: some View {
        ZStack {
            DS.Color.surfaceSunken
            if hasPicture {
                AVPlayerLayerView(player: engine.player)
                    .accessibilityIdentifier("videoPreview")
            } else {
                Text("This item has no video")
                    .font(DS.Text.body)
                    .foregroundStyle(DS.Color.textTertiary)
            }
        }
    }
}
