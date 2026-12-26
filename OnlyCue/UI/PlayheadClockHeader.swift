import SwiftUI

/// The clock module's large playhead readout. Reads `PlayerEngine.currentTime`
/// (Observation-tracked) so it ticks in lock-step with the transport, and renders
/// as SMPTE timecode at the project's configured framerate.
struct PlayheadClockHeader: View {

    let engine: PlayerEngine
    var fontSize: CGFloat = Self.standardFontSize
    @Environment(\.projectFramerate) private var framerate

    static let standardFontSize: CGFloat = 34

    /// The largest digits that fit an area of `size`, which the clip's name
    /// and the Follow MA2 button share, so a module made larger can be read from further away.
    static func fontSize(fitting size: CGSize) -> CGFloat {
        max(standardFontSize, min(size.width * 0.094, (size.height - 68) / 1.2))
    }

    var body: some View {
        VStack(spacing: 2) {
            Text(TimeFormat.smpte(engine.currentTime, rate: framerate))
                .font(.system(size: fontSize, weight: .semibold, design: .monospaced))
                .monospacedDigit()
                .foregroundStyle(.primary)
                // Issue #297: a fixed 30pt monospaced timecode reports a
                // large intrinsic minimum width. Without bounding it, that
                // min can exceed the inspector column minimum and feed the
                // NSSplitView constraint loop during divider tracking.
                // lineLimit + minimumScaleFactor lets it shrink instead of
                // forcing the hosting view's min width up.
                .lineLimit(1)
                .minimumScaleFactor(0.5)
                .accessibilityIdentifier("playheadClock")
                .frame(maxWidth: .infinity, alignment: .center)
                // Audit §7.10 / Figma 318:1228: the framerate caption sits at the
                // top-right of the clock — lowercase and quiet, the short
                // `30 fps` form (not the verbose Settings displayName).
                .overlay(alignment: .topTrailing) {
                    Text(framerate.shortDisplayName)
                        .font(DS.Text.label)
                        .foregroundStyle(DS.Color.textTertiary)
                        .padding(.trailing, DS.Space.sm)
                        .accessibilityIdentifier("playheadFramerateCaption")
                }
                // Timecode-output state, mirrored opposite the framerate caption
                // so the quiet captions balance the clock (#794 MTC, #796 LTC).
                .overlay(alignment: .topLeading) {
                    HStack(spacing: DS.Space.xs) {
                        LTCStatusPill()
                        MTCStatusPill()
                    }
                    .padding(.leading, DS.Space.sm)
                }
            MA2FollowPill()
        }
        .padding(.top, 4)
        .accessibilityElement(children: .contain)
    }
}
