import CoreGraphics

/// One editor mode's modules: where each one sits, and which are hidden.
///
/// A hidden module keeps its place in the layout, so showing it again puts it
/// back where it was, at the size it had.
struct ModuleArrangement: Codable, Equatable {

    private(set) var layout: ModuleLayout
    private(set) var hidden: Set<ModuleKind>

    /// No arrangement may need more than this, so every one opens on every Mac.
    static let largestMinimum = CGSize(width: 1280, height: 700)

    init(_ layout: ModuleLayout, hidden: Set<ModuleKind> = []) {
        self.layout = layout
        self.hidden = hidden
    }

    // MARK: - Reading

    var visible: [ModuleKind] { layout.modules.filter { !hidden.contains($0) } }

    /// Whether the module is on screen, rather than hidden or behind a tab. For a
    /// module that is itself `absent`, whether it would be if it had something to
    /// show.
    func isInFront(_ kind: ModuleKind, without absent: Set<ModuleKind> = []) -> Bool {
        let offScreen = hidden.union(absent.subtracting([kind]))
        return layout.frames(in: Self.largestMinimum, without: offScreen).groups.contains { $0.front == kind }
    }

    /// The smallest size every visible module fits in.
    var minimumSize: CGSize { layout.minimumSize(without: hidden) ?? .zero }

    private var fitsEveryMac: Bool {
        minimumSize.width <= Self.largestMinimum.width && minimumSize.height <= Self.largestMinimum.height
    }

    var isValid: Bool { layout.isValid && !visible.isEmpty && fitsEveryMac }

    /// `absent` modules have nothing to show at the moment, so they take no space.
    func frames(in size: CGSize, without absent: Set<ModuleKind> = []) -> ModuleLayout.Frames {
        layout.frames(in: size, without: hidden.union(absent))
    }

    // MARK: - Changing

    func moving(_ divider: ModuleLayout.Divider, by distance: CGFloat) -> Self {
        Self(layout.moving(divider, by: distance), hidden: hidden)
    }

    enum Placement: Equatable {
        case moved(ModuleArrangement)
        /// The result would need more room than every Mac has.
        case noRoom
        /// The module is already there, or can't go there.
        case unchanged
    }

    func placement(
        of kind: ModuleKind,
        at destination: ModuleLayout.Destination,
        in size: CGSize,
        without absent: Set<ModuleKind> = []
    ) -> Placement {
        let offScreen = hidden.union(absent)
        guard let placed = layout.placing(kind, at: destination, in: size, without: offScreen) else { return .unchanged }
        let result = Self(placed, hidden: hidden.subtracting([kind]))
        let movesSomething = placed.outline(without: result.hidden.union(absent)) != layout.outline(without: offScreen)
        guard movesSomething else { return .unchanged }
        return result.fitsEveryMac ? .moved(result) : .noRoom
    }

    /// Moves `kind`, or nil when that is not possible or changes nothing.
    func placing(
        _ kind: ModuleKind,
        at destination: ModuleLayout.Destination,
        in size: CGSize,
        without absent: Set<ModuleKind> = []
    ) -> Self? {
        guard case .moved(let result) = placement(of: kind, at: destination, in: size, without: absent) else { return nil }
        return result
    }

    func bringingToFront(_ kind: ModuleKind) -> Self {
        Self(layout.bringingToFront(kind), hidden: hidden)
    }

    /// nil when `kind` is the last visible module.
    func hiding(_ kind: ModuleKind) -> Self? {
        let result = Self(layout, hidden: hidden.union([kind]))
        return result.visible.isEmpty ? nil : result
    }

    /// Shows `kind` in front, where it was before. If there is no longer room
    /// for it there, it joins the largest area that takes tabs. nil when it does
    /// not fit anywhere.
    func showing(_ kind: ModuleKind, in size: CGSize, without absent: Set<ModuleKind> = []) -> Self? {
        if layout.contains(kind) {
            let result = Self(layout.bringingToFront(kind), hidden: hidden.subtracting([kind]))
            if result.fitsEveryMac { return result }
        }
        let areas = frames(in: size, without: absent).groups
            .sorted { $0.frame.width * $0.frame.height > $1.frame.width * $1.frame.height }
            .map { ModuleLayout.Destination.tab(with: $0.front) }
        return (areas + [.windowEdge(.bottom), .windowEdge(.right)]).lazy
            .compactMap { placing(kind, at: $0, in: size, without: absent) }
            .first
    }

    /// Hides a module that is on screen, and shows one that is not.
    func toggling(_ kind: ModuleKind, in size: CGSize, without absent: Set<ModuleKind> = []) -> Self? {
        isInFront(kind, without: absent) ? hiding(kind) : showing(kind, in: size, without: absent)
    }
}
