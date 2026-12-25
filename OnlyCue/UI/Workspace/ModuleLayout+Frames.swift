import CoreGraphics

/// Turning an arrangement into rectangles.
extension ModuleLayout {

    struct GroupFrame: Equatable {
        /// Modules with something to show, in tab order.
        var modules: [ModuleKind]
        var front: ModuleKind
        var frame: CGRect
    }

    /// `path` leads to a split, one child index per level. The gap follows that
    /// split's child at `index`.
    struct DividerID: Hashable {
        var path: [Int]
        var index: Int
    }

    /// A gap that can be dragged.
    struct Divider: Equatable, Identifiable {
        var id: DividerID
        var axis: Axis
        var frame: CGRect
        /// How far the gap can move each way before a side hits its minimum.
        var range: ClosedRange<CGFloat>
        /// Current length of the split's visible children, by child index.
        fileprivate(set) var lengths: [Int: CGFloat]
        fileprivate(set) var next: Int
    }

    struct Frames: Equatable {
        var groups: [GroupFrame] = []
        var dividers: [Divider] = []
        fileprivate var lengths: [(path: [Int], byIndex: [Int: CGFloat])] = []

        static func == (lhs: Self, rhs: Self) -> Bool {
            lhs.groups == rhs.groups && lhs.dividers == rhs.dividers
        }
    }

    /// Lays the arrangement out in `size`. `absent` modules have nothing to show
    /// at the moment, so they take no space, but stay in the arrangement.
    func frames(in size: CGSize, without absent: Set<ModuleKind> = []) -> Frames {
        var result = Frames()
        place(in: CGRect(origin: .zero, size: size), absent: absent, path: [], into: &result)
        return result
    }

    /// Moves a divider by `distance`, stopping where either side would get too
    /// small.
    func moving(_ divider: Divider, by distance: CGFloat) -> Self {
        let distance = min(max(distance, divider.range.lowerBound), divider.range.upperBound)
        var lengths = divider.lengths
        lengths[divider.id.index]? += distance
        lengths[divider.next]? -= distance
        return updatingSplit(at: divider.id.path) { $0.adopt(lengths) }
    }

    /// The same arrangement with its shares set to the lengths it has in `size`.
    func measured(in size: CGSize, without absent: Set<ModuleKind> = []) -> Self {
        var result = self
        var seen: Set<[Int]> = []
        for length in frames(in: size, without: absent).lengths where seen.insert(length.path).inserted {
            result = result.updatingSplit(at: length.path) { $0.adopt(length.byIndex) }
        }
        return result
    }

    private func updatingSplit(at path: [Int], _ change: (inout Split) -> Void) -> Self {
        guard case .split(var split) = self else { return self }
        if let first = path.first {
            guard split.children.indices.contains(first) else { return self }
            split.children[first].node = split.children[first].node.updatingSplit(at: Array(path.dropFirst()), change)
        } else {
            change(&split)
        }
        return .split(split)
    }

    private func place(in rect: CGRect, absent: Set<ModuleKind>, path: [Int], into result: inout Frames) {
        switch self {
        case .tabs(let group):
            let showing = group.modules.filter { !absent.contains($0) }
            guard let first = showing.first else { return }
            let front = showing.contains(group.front) ? group.front : first
            result.groups.append(GroupFrame(modules: showing, front: front, frame: rect))
        case .split(let split):
            place(split, in: rect, absent: absent, path: path, into: &result)
        }
    }

    private func place(
        _ split: Split,
        in rect: CGRect,
        absent: Set<ModuleKind>,
        path: [Int],
        into result: inout Frames
    ) {
        let isRow = split.axis == .row
        let items = split.children.enumerated().compactMap { index, child -> Item? in
            guard let minimum = child.node.minimumSize(without: absent) else { return nil }
            let isFixed = !isRow && child.node == .module(.transport)
            return Item(
                index: index,
                share: child.share,
                minimum: isRow ? minimum.width : minimum.height,
                isFixed: isFixed,
                isElastic: child.node.isElastic(along: split.axis, without: absent)
            )
        }
        let total = isRow ? rect.width : rect.height
        let lengths = Self.lengths(of: items, in: total - Self.gap * CGFloat(max(items.count - 1, 0)))
        let byIndex = Dictionary(uniqueKeysWithValues: zip(items.map(\.index), lengths))
        result.lengths.append((path, byIndex))

        var offset = isRow ? rect.minX : rect.minY
        for (position, item) in items.enumerated() {
            let length = lengths[position]
            let frame = isRow
                ? CGRect(x: offset, y: rect.minY, width: length, height: rect.height)
                : CGRect(x: rect.minX, y: offset, width: rect.width, height: length)
            split.children[item.index].node.place(in: frame, absent: absent, path: path + [item.index], into: &result)
            offset += length
            guard position + 1 < items.count else { break }
            let next = items[position + 1]
            if !item.isFixed, !next.isFixed {
                result.dividers.append(Divider(
                    id: .init(path: path, index: item.index),
                    axis: split.axis,
                    frame: isRow
                        ? CGRect(x: offset, y: rect.minY, width: Self.gap, height: rect.height)
                        : CGRect(x: rect.minX, y: offset, width: rect.width, height: Self.gap),
                    range: min(item.minimum - length, 0)...max(lengths[position + 1] - next.minimum, 0),
                    lengths: byIndex,
                    next: next.index
                ))
            }
            offset += Self.gap
        }
    }

    private struct Item {
        var index: Int
        var share: CGFloat
        var minimum: CGFloat
        var isFixed: Bool
        var isElastic: Bool
    }

    private func isElastic(along axis: Axis, without absent: Set<ModuleKind>) -> Bool {
        modules.contains { !absent.contains($0) && $0.isElastic(along: axis) }
    }

    /// Divides `available`. Children that keep their size get it, and the elastic
    /// ones split what is left by weight. Without an elastic child everything
    /// scales. Anything that would come out too small gets its minimum, and the
    /// rest is divided again.
    private static func lengths(of items: [Item], in available: CGFloat) -> [CGFloat] {
        var result = items.map(\.minimum)
        var open = Array(items.indices)
        var left = available
        if items.contains(where: { !$0.isFixed }) {
            open.removeAll { items[$0].isFixed }
            left -= items.filter(\.isFixed).map(\.minimum).reduce(0, +)
        }
        while !open.isEmpty {
            let wanted = Self.wanted(open.map { items[$0] }, in: left)
            let short = zip(open, wanted).filter { $1 < items[$0].minimum }.map(\.0)
            // All short means the space is too small. Keep the minimums and let the
            // window clip, which its own minimum size normally prevents.
            guard short.count < open.count else { break }
            guard !short.isEmpty else {
                for (index, length) in zip(open, wanted) { result[index] = length }
                break
            }
            left -= short.map { items[$0].minimum }.reduce(0, +)
            open.removeAll { short.contains($0) }
        }
        return result
    }

    private static func wanted(_ items: [Item], in available: CGFloat) -> [CGFloat] {
        let weights = items.filter(\.isElastic).map(\.share).reduce(0, +)
        guard weights > 0 else {
            let total = items.map(\.share).reduce(0, +)
            return items.map { available * $0.share / total }
        }
        let slack = available - items.filter { !$0.isElastic }.map(\.share).reduce(0, +)
        return items.map { $0.isElastic ? slack * $0.share / weights : $0.share }
    }
}

extension ModuleLayout.Split {

    /// Takes the lengths of the children on screen as their shares. If some are
    /// not on screen, the visible elastic ones keep their combined weight, so the
    /// others come back at the proportion they had.
    fileprivate mutating func adopt(_ lengths: [Int: CGFloat]) {
        let elastic = lengths.keys.filter { index in
            children[index].node.modules.contains { $0.isElastic(along: axis) }
        }
        let before = elastic.map { children[$0].share }.reduce(0, +)
        let after = elastic.compactMap { lengths[$0] }.reduce(0, +)
        let scale = lengths.count < children.count && after > 0 ? before / after : 1
        for (index, length) in lengths {
            children[index].share = elastic.contains(index) ? length * scale : length
        }
    }
}
