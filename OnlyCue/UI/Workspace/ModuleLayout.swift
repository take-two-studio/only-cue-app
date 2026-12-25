import CoreGraphics

/// Where modules sit: splits all the way down to groups of tabs.
///
/// A pure value with no window or view behind it. Each module appears at most
/// once, so any module in a group identifies that group.
indirect enum ModuleLayout: Equatable {
    case tabs(TabGroup)
    case split(Split)

    enum Axis: String, Codable {
        /// Children side by side.
        case row
        /// Children stacked.
        case column
    }

    struct TabGroup: Codable, Equatable {
        var modules: [ModuleKind]
        var front: ModuleKind
    }

    struct Split: Codable, Equatable {
        var axis: Axis
        var children: [Child]
    }

    /// `share` is a length in points for a child that keeps its size, and a weight
    /// for one that takes up the slack (`ModuleKind.isElastic`).
    struct Child: Codable, Equatable {
        var share: CGFloat
        var node: ModuleLayout
    }

    /// Where a dragged module can land relative to a group, or to the window.
    enum Edge: CaseIterable {
        case left, right, top, bottom

        var axis: Axis { self == .left || self == .right ? .row : .column }
        var isLeading: Bool { self == .left || self == .top }
    }

    enum Destination: Equatable {
        case tab(with: ModuleKind)
        case beside(ModuleKind, Edge)
        case windowEdge(Edge)
    }

    /// The gap between two modules, which doubles as the resize handle.
    static let gap: CGFloat = 6
    /// The share of the window a module takes when dropped on the window's edge.
    static let windowEdgeShare: CGFloat = 0.25

    static func module(_ kind: ModuleKind) -> Self { .group([kind], front: kind) }

    static func group(_ modules: [ModuleKind], front: ModuleKind) -> Self {
        .tabs(TabGroup(modules: modules, front: front))
    }

    static func row(_ children: (CGFloat, Self)...) -> Self { .split(.row, children) }
    static func column(_ children: (CGFloat, Self)...) -> Self { .split(.column, children) }

    private static func split(_ axis: Axis, _ children: [(CGFloat, Self)]) -> Self {
        .split(Split(axis: axis, children: children.map { Child(share: $0.0, node: $0.1) }))
    }
}

// MARK: - Reading

extension ModuleLayout {

    /// Every module in the layout, including those behind another tab.
    var modules: [ModuleKind] {
        switch self {
        case .tabs(let group): group.modules
        case .split(let split): split.children.flatMap(\.node.modules)
        }
    }

    func contains(_ kind: ModuleKind) -> Bool { modules.contains(kind) }

    func group(containing kind: ModuleKind) -> TabGroup? {
        switch self {
        case .tabs(let group): group.modules.contains(kind) ? group : nil
        case .split(let split): split.children.lazy.compactMap { $0.node.group(containing: kind) }.first
        }
    }

    /// The smallest size the modules other than `absent` still fit in, or nil
    /// when that leaves nothing.
    func minimumSize(without absent: Set<ModuleKind>) -> CGSize? {
        switch self {
        case .tabs(let group):
            let sizes = group.modules.filter { !absent.contains($0) }.map(\.minimumSize)
            guard !sizes.isEmpty else { return nil }
            return CGSize(width: sizes.map(\.width).max() ?? 0, height: sizes.map(\.height).max() ?? 0)
        case .split(let split):
            let sizes = split.children.compactMap { $0.node.minimumSize(without: absent) }
            guard !sizes.isEmpty else { return nil }
            let gaps = Self.gap * CGFloat(sizes.count - 1)
            switch split.axis {
            case .row:
                return CGSize(
                    width: sizes.map(\.width).reduce(gaps, +),
                    height: sizes.map(\.height).max() ?? 0
                )
            case .column:
                return CGSize(
                    width: sizes.map(\.width).max() ?? 0,
                    height: sizes.map(\.height).reduce(gaps, +)
                )
            }
        }
    }
}

// MARK: - Changing

extension ModuleLayout {

    /// Moves `kind` to `destination`, or nil when that is not possible.
    ///
    /// `size` is the space the layout has now, and `absent` the modules that are
    /// not on screen, so new areas start out at sensible sizes.
    func placing(
        _ kind: ModuleKind,
        at destination: Destination,
        in size: CGSize,
        without absent: Set<ModuleKind> = []
    ) -> Self? {
        // Measured before, for the sizes the others should keep, and after, for
        // the space there is to split.
        guard let rest = measured(in: size, without: absent)
            .removing(kind, without: absent)?
            .measured(in: size, without: absent)
        else { return nil }
        let result: Self
        switch destination {
        case .tab(let other):
            guard kind.allowsTabs, other.allowsTabs, rest.contains(other) else { return nil }
            guard group(containing: other)?.modules.contains(kind) != true else { return nil }
            result = rest.replacingGroup(containing: other) { group in
                .group(group.modules + [kind], front: kind)
            }
        case let .beside(other, edge):
            // Splitting a group with one of its own tabs is fine, as long as
            // another tab on screen stays behind.
            let anchor = other == kind
                ? group(containing: kind)?.modules.first { $0 != kind && !absent.contains($0) }
                : other
            guard let anchor, rest.contains(anchor) else { return nil }
            let area = rest.frames(in: size, without: absent).groups.first { $0.modules.contains(anchor) }
            result = rest.replacingGroup(containing: anchor) { group in
                Self.pair(.module(kind), 0.5, .tabs(group), edge, in: area?.frame.size ?? size)
            }
        case .windowEdge(let edge):
            result = Self.pair(.module(kind), Self.windowEdgeShare, rest, edge, in: size)
        }
        return result.tidied(without: absent.subtracting([kind]))
    }

    /// nil when `kind` is the only module.
    private func removing(_ kind: ModuleKind, without absent: Set<ModuleKind>) -> Self? {
        dropping(kind)?.tidied(without: absent)
    }

    /// How the modules on screen are arranged, whatever their sizes. nil when
    /// none are.
    func outline(without absent: Set<ModuleKind>) -> Self? {
        switch self {
        case .tabs(let group):
            guard let front = group.front(without: absent) else { return nil }
            return .group(group.modules.filter { !absent.contains($0) }, front: front)
        case .split(var split):
            split.children = split.children.compactMap { child in
                child.node.outline(without: absent).map { Child(share: 1, node: $0) }
            }
            return Self.split(split).tidied(without: [])?.withEqualShares
        }
    }

    private var withEqualShares: Self {
        guard case .split(var split) = self else { return self }
        split.children = split.children.map { Child(share: 1, node: $0.node.withEqualShares) }
        return .split(split)
    }

    func bringingToFront(_ kind: ModuleKind) -> Self {
        replacingGroup(containing: kind) { .group($0.modules, front: kind) }
    }

    private static func pair(
        _ added: Self,
        _ fraction: CGFloat,
        _ rest: Self,
        _ edge: Edge,
        in size: CGSize
    ) -> Self {
        let length = max((edge.axis == .row ? size.width : size.height) - gap, 1)
        let children = [
            Child(share: length * fraction, node: added),
            Child(share: length * (1 - fraction), node: rest)
        ]
        return .split(Split(axis: edge.axis, children: edge.isLeading ? children : children.reversed()))
    }

    private func replacingGroup(containing kind: ModuleKind, with change: (TabGroup) -> Self) -> Self {
        switch self {
        case .tabs(let group):
            return group.modules.contains(kind) ? change(group) : self
        case .split(var split):
            for index in split.children.indices {
                split.children[index].node = split.children[index].node.replacingGroup(containing: kind, with: change)
            }
            return .split(split)
        }
    }

    private func dropping(_ kind: ModuleKind) -> Self? {
        switch self {
        case .tabs(var group):
            guard let index = group.modules.firstIndex(of: kind) else { return self }
            group.modules.remove(at: index)
            guard !group.modules.isEmpty else { return nil }
            if group.front == kind { group.front = group.modules[min(index, group.modules.count - 1)] }
            return .tabs(group)
        case .split(var split):
            split.children = split.children.compactMap { child in
                child.node.dropping(kind).map { Child(share: child.share, node: $0) }
            }
            return split.children.isEmpty ? nil : .split(split)
        }
    }

    /// Unwraps splits with one child and merges a split into a parent running
    /// the same way, so equal-looking arrangements are equal values. Only modules
    /// that are not `absent` take up the merged split's space.
    private func tidied(without absent: Set<ModuleKind>) -> Self? {
        guard case .split(let split) = self else { return self }
        var children: [Child] = []
        for child in split.children {
            guard let node = child.node.tidied(without: absent) else { continue }
            if case .split(let inner) = node, inner.axis == split.axis {
                let onScreen = inner.children.filter { $0.node.minimumSize(without: absent) != nil }
                let filling = onScreen.isEmpty ? inner.children : onScreen
                let gaps = Self.gap * CGFloat(filling.count - 1)
                let scale = max(child.share - gaps, 1) / filling.map(\.share).reduce(0, +)
                children += inner.children.map { Child(share: $0.share * scale, node: $0.node) }
            } else {
                children.append(Child(share: child.share, node: node))
            }
        }
        guard children.count > 1 else { return children.first?.node }
        return .split(Split(axis: split.axis, children: children))
    }
}
