import SwiftUI

/// The bar above a module: its name, or one tab per module sharing the area.
/// Dragging a name moves that module. Dragging the rest of the bar moves the one
/// in front.
struct ModuleHeader: View {

    let modules: [ModuleKind]
    let front: ModuleKind
    /// Short text at the end, such as a count.
    let detail: String?
    let onSelect: (ModuleKind) -> Void
    let onHide: (ModuleKind) -> Void
    let dragging: (ModuleKind) -> AnyGesture<Void>

    var body: some View {
        HStack(spacing: 0) {
            ForEach(modules) { kind in
                if modules.count > 1 { tab(kind) } else { name(kind) }
            }
            Spacer(minLength: DS.Space.xs)
            if let detail {
                Text(detail)
                    .font(DS.Text.label)
                    .foregroundStyle(DS.Color.textSecondary)
                    .monospacedDigit()
                    .padding(.trailing, DS.Space.md)
            }
        }
        .lineLimit(1)
        .frame(height: ModuleKind.headerHeight)
        .contentShape(Rectangle())
        .gesture(dragging(front))
        .contextMenu { hideButton(front) }
        .dsHairline(edge: .bottom)
    }

    private func name(_ kind: ModuleKind) -> some View {
        Text(kind.title)
            .dsSectionHeader()
            .padding(.horizontal, DS.Space.md)
            .frame(maxHeight: .infinity)
            .accessibilityIdentifier("moduleHeader-\(kind.rawValue)")
    }

    private func tab(_ kind: ModuleKind) -> some View {
        let isFront = kind == front
        return Text(kind.title)
            .dsSectionHeader(isFront ? DS.Color.textPrimary : DS.Color.textTertiary)
            .padding(.horizontal, DS.Space.md)
            .frame(maxHeight: .infinity)
            .background(isFront ? DS.Color.selection : DS.Color.panel)
            .contentShape(Rectangle())
            .onTapGesture { onSelect(kind) }
            .gesture(dragging(kind))
            .contextMenu { hideButton(kind) }
            .accessibilityAddTraits(isFront ? [.isButton, .isSelected] : .isButton)
            .accessibilityIdentifier("moduleHeader-\(kind.rawValue)")
    }

    private func hideButton(_ kind: ModuleKind) -> some View {
        Button("Hide \(kind.title)") { onHide(kind) }
    }
}

/// While a module is dragged: where it would land, and its name at the pointer.
struct ModuleDropPreview: View {

    let kind: ModuleKind
    let location: CGPoint
    let drop: ModuleDrop?
    let window: CGSize

    @State private var labelSize = CGSize.zero

    var body: some View {
        let label = ModuleDrop.labelOrigin(at: location, size: labelSize, in: window)
        ZStack(alignment: .topLeading) {
            if let drop {
                let color = drop.result == nil ? DS.Color.textTertiary : DS.Color.cueIndigo
                RoundedRectangle(cornerRadius: DS.Radius.sm)
                    .fill(color.opacity(0.25))
                    .strokeBorder(color, lineWidth: 2)
                    .frame(width: drop.highlight.width, height: drop.highlight.height)
                    .offset(x: drop.highlight.minX, y: drop.highlight.minY)
            }
            Group {
                if let drop, drop.result == nil { Text("Not enough room") } else { Text(kind.title) }
            }
            .font(DS.Text.body)
            .foregroundStyle(DS.Color.textPrimary)
            .padding(.horizontal, DS.Space.sm)
            .padding(.vertical, DS.Space.xs)
            .background(DS.Color.selection, in: RoundedRectangle(cornerRadius: DS.Radius.sm))
            .fixedSize()
            .background {
                GeometryReader { proxy in
                    Color.clear.onChange(of: proxy.size, initial: true) { _, size in labelSize = size }
                }
            }
            .offset(x: label.x, y: label.y)
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}
