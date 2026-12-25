import SwiftUI

/// Draws an arrangement of modules, and lets the gaps between them and the
/// modules themselves be dragged.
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

    private struct Move: Equatable {
        var kind: ModuleKind
        var location: CGPoint
    }

    /// `@GestureState`, so an interrupted drag can't leave the window half changed.
    @GestureState private var resize: Resize?
    @GestureState private var move: Move?

    /// How far a header has to be dragged to pick the module up. Less counts as
    /// a click.
    private static var pickUpDistance: CGFloat { 5 }
    private static var space: String { "workspace" }

    var body: some View {
        GeometryReader { proxy in
            let size = proxy.size
            let frames = resized(in: size).frames(in: size, without: absent)
            ZStack(alignment: .topLeading) {
                ForEach(frames.groups, id: \.front) { group in
                    ModuleView(header: header(for: group, in: size)) { content(group.front) }
                        .opacity(move?.kind == group.front && group.modules.count == 1 ? 0.5 : 1)
                        .placed(in: group.frame)
                }
                ForEach(frames.dividers) { divider in
                    ModuleDivider(divider: divider) { distance in
                        onChange(arrangement.moving(divider, by: distance))
                    }
                    .gesture(drag(divider, in: size))
                    .placed(in: divider.frame)
                }
                if let move {
                    ModuleDropPreview(
                        kind: move.kind,
                        location: move.location,
                        drop: arrangement.drop(of: move.kind, at: move.location, in: size, without: absent),
                        window: size
                    )
                }
            }
            .coordinateSpace(.named(Self.space))
        }
        .background(DS.Color.surfaceSunken)
    }

    private func header(for group: ModuleLayout.GroupFrame, in size: CGSize) -> ModuleHeader {
        ModuleHeader(
            modules: group.modules,
            front: group.front,
            detail: detail(group.front),
            onSelect: { onChange(arrangement.bringingToFront($0)) },
            onHide: { kind in arrangement.hiding(kind).map(onChange) },
            dragging: { AnyGesture(moving($0, in: size).map { _ in }) }
        )
    }

    private func moving(_ kind: ModuleKind, in size: CGSize) -> some Gesture<DragGesture.Value> {
        DragGesture(minimumDistance: Self.pickUpDistance, coordinateSpace: .named(Self.space))
            .updating($move) { value, state, _ in
                state = Move(kind: kind, location: value.location)
            }
            .onEnded { value in
                arrangement.drop(of: kind, at: value.location, in: size, without: absent)?.result.map(onChange)
            }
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

/// One area: a header above the content of the module in front.
private struct ModuleView<Content: View>: View {

    let header: ModuleHeader
    @ViewBuilder let content: Content

    var body: some View {
        VStack(spacing: 0) {
            header
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(DS.Color.panel)
        .clipShape(RoundedRectangle(cornerRadius: DS.Radius.sm))
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("module-\(header.front.rawValue)")
        .accessibilityLabel(header.front.title)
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
