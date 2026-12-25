import SwiftUI

/// Draws an arrangement of modules and lets the gaps between them be dragged.
///
/// Every module is a sibling with a computed frame, never a view nested in a
/// split. Moving a module changes its frame and keeps its identity, so the
/// waveform is not decoded again and the video does not reload.
struct WorkspaceView<Content: View>: View {

    let arrangement: ModuleArrangement
    /// Modules with nothing to show right now. They take no space.
    var absent: Set<ModuleKind> = []
    /// Short text at the end of a module's header, such as a count.
    var detail: (ModuleKind) -> String? = { _ in nil }
    let onChange: (ModuleArrangement) -> Void
    @ViewBuilder let content: (ModuleKind) -> Content

    private struct Resize {
        var divider: ModuleLayout.DividerID
        var distance: CGFloat
    }

    /// `@GestureState`, so an interrupted drag can't leave the window half resized.
    @GestureState private var resize: Resize?

    var body: some View {
        GeometryReader { proxy in
            let size = proxy.size
            let frames = resized(in: size).frames(in: size, without: absent)
            ZStack(alignment: .topLeading) {
                ForEach(frames.groups, id: \.front) { group in
                    ModuleView(kind: group.front, detail: detail(group.front)) { content(group.front) }
                        .placed(in: group.frame)
                }
                ForEach(frames.dividers) { divider in
                    ModuleDivider(divider: divider) { distance in
                        onChange(arrangement.moving(divider, by: distance))
                    }
                    .gesture(drag(divider, in: size))
                    .placed(in: divider.frame)
                }
            }
        }
        .background(DS.Color.surfaceSunken)
    }

    /// Measured from the arrangement at the start of the drag, because the
    /// divider itself moves along with the pointer.
    private func resized(in size: CGSize) -> ModuleArrangement {
        guard let resize else { return arrangement }
        return moving(resize.divider, by: resize.distance, in: size)
    }

    private func moving(
        _ id: ModuleLayout.DividerID,
        by distance: CGFloat,
        in size: CGSize
    ) -> ModuleArrangement {
        let dividers = arrangement.frames(in: size, without: absent).dividers
        guard let divider = dividers.first(where: { $0.id == id }) else { return arrangement }
        return arrangement.moving(divider, by: distance)
    }

    /// A distance of 1, not 0, so that a plain click on the gap does nothing.
    private func drag(_ divider: ModuleLayout.Divider, in size: CGSize) -> some Gesture {
        func distance(_ value: DragGesture.Value) -> CGFloat {
            divider.axis == .row ? value.translation.width : value.translation.height
        }
        return DragGesture(minimumDistance: 1, coordinateSpace: .global)
            .updating($resize) { value, state, _ in
                state = Resize(divider: divider.id, distance: distance(value))
            }
            .onEnded { value in
                onChange(moving(divider.id, by: distance(value), in: size))
            }
    }
}

/// One module: a header above its content.
private struct ModuleView<Content: View>: View {

    let kind: ModuleKind
    let detail: String?
    @ViewBuilder let content: Content

    var body: some View {
        VStack(spacing: 0) {
            ModuleHeader(kind: kind, detail: detail)
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(DS.Color.panel)
        .clipShape(RoundedRectangle(cornerRadius: DS.Radius.sm))
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("module-\(kind.rawValue)")
        .accessibilityLabel(kind.title)
    }
}

private struct ModuleHeader: View {

    let kind: ModuleKind
    let detail: String?

    var body: some View {
        HStack(spacing: DS.Space.sm) {
            Text(kind.title)
                .dsSectionHeader()
            Spacer(minLength: DS.Space.xs)
            if let detail {
                Text(detail)
                    .font(DS.Text.label)
                    .foregroundStyle(DS.Color.textSecondary)
                    .monospacedDigit()
            }
        }
        .lineLimit(1)
        .padding(.horizontal, DS.Space.md)
        .frame(height: ModuleKind.headerHeight)
        .dsHairline(edge: .bottom)
    }
}

/// The gap between two modules.
private struct ModuleDivider: View {

    let divider: ModuleLayout.Divider
    let onMove: (CGFloat) -> Void

    /// How far one VoiceOver adjustment moves the gap.
    private static let step: CGFloat = 20

    @State private var isHovering = false

    private var name: String {
        (divider.id.path + [divider.id.index]).map(String.init).joined(separator: "-")
    }

    var body: some View {
        (isHovering ? DS.Color.borderStrong : DS.Color.surfaceSunken)
            .contentShape(Rectangle())
            .onContinuousHover { phase in
                switch phase {
                case .active:
                    isHovering = true
                    (divider.axis == .row ? NSCursor.resizeLeftRight : .resizeUpDown).set()
                case .ended:
                    isHovering = false
                    NSCursor.arrow.set()
                }
            }
            .accessibilityElement()
            .accessibilityIdentifier("moduleDivider-\(name)")
            .accessibilityLabel(divider.axis == .row ? Text("Module width") : Text("Module height"))
            .accessibilityValue("\(Int(divider.length)) points")
            .accessibilityAdjustableAction { direction in
                switch direction {
                case .increment: onMove(Self.step)
                case .decrement: onMove(-Self.step)
                @unknown default: break
                }
            }
    }
}

extension View {

    /// Places the view at `frame` in a top-leading `ZStack`, with its edges on
    /// whole points so text and hairlines stay sharp.
    fileprivate func placed(in frame: CGRect) -> some View {
        let left = frame.minX.rounded(), top = frame.minY.rounded()
        return self
            .frame(width: max(frame.maxX.rounded() - left, 0), height: max(frame.maxY.rounded() - top, 0))
            .offset(x: left, y: top)
    }
}
