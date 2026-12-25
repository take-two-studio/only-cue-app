import CoreGraphics

/// Where a dragged module would land if it were released now.
struct ModuleDrop: Equatable {

    var destination: ModuleLayout.Destination
    /// The area the module would take.
    var highlight: CGRect
    /// nil when there is not enough room, and releasing changes nothing.
    var result: ModuleArrangement?

    /// How close to the window's edge the pointer has to be to use the whole side.
    static let windowEdgeDepth: CGFloat = 14
    /// How much of a module, from each edge, means "beside it" and not "as a tab".
    static let edgeShare: CGFloat = 0.28

    /// Below and to the right of the pointer, or as far as fits in the window.
    static func labelOrigin(at pointer: CGPoint, size: CGSize, in window: CGSize) -> CGPoint {
        CGPoint(
            x: max(min(pointer.x + 12, window.width - size.width), 0),
            y: max(min(pointer.y + 12, window.height - size.height), 0)
        )
    }
}

extension ModuleArrangement {

    /// What releasing `kind` at `point` would do, or nil when it would do nothing.
    func drop(
        of kind: ModuleKind,
        at point: CGPoint,
        in size: CGSize,
        without absent: Set<ModuleKind> = []
    ) -> ModuleDrop? {
        let window = CGRect(origin: .zero, size: size)
        guard window.contains(point) else { return nil }
        let group = frames(in: size, without: absent).groups.first {
            // Half a gap each way, so the pointer is always over some module.
            $0.frame.insetBy(dx: -ModuleLayout.gap / 2, dy: -ModuleLayout.gap / 2).contains(point)
        }
        // A slip while clicking a header. Checked first because the header may
        // touch the edge of the window.
        if let group, group.modules.contains(kind), point.y < group.frame.minY + ModuleKind.headerHeight { return nil }

        let target: (destination: ModuleLayout.Destination, highlight: CGRect)
        if let edge = Self.nearestEdge(to: point, in: window, within: ModuleDrop.windowEdgeDepth) {
            target = (.windowEdge(edge), window.part(ModuleLayout.windowEdgeShare, at: edge))
        } else if let group {
            target = Self.target(for: kind, at: point, over: group)
        } else {
            return nil
        }

        switch placement(of: kind, at: target.destination, in: size, without: absent) {
        case .moved(let result):
            return ModuleDrop(destination: target.destination, highlight: target.highlight, result: result)
        case .noRoom:
            return ModuleDrop(destination: target.destination, highlight: target.highlight, result: nil)
        case .unchanged:
            return nil
        }
    }

    private static func target(
        for kind: ModuleKind,
        at point: CGPoint,
        over group: ModuleLayout.GroupFrame
    ) -> (destination: ModuleLayout.Destination, highlight: CGRect) {
        let frame = group.frame
        let takesTabs = kind.allowsTabs && group.front.allowsTabs
        let isOnHeader = point.y < frame.minY + ModuleKind.headerHeight
        let unit = CGRect(x: 0, y: 0, width: 1, height: 1)
        let relative = CGPoint(x: (point.x - frame.minX) / frame.width, y: (point.y - frame.minY) / frame.height)
        // Without tabs there is no middle, so the nearest edge always counts.
        let reach = takesTabs ? ModuleDrop.edgeShare : 1
        if !(takesTabs && isOnHeader), let edge = nearestEdge(to: relative, in: unit, within: reach) {
            return (.beside(group.front, edge), frame.part(0.5, at: edge))
        }
        return (.tab(with: group.front), frame)
    }

    private static func nearestEdge(
        to point: CGPoint,
        in rect: CGRect,
        within reach: CGFloat
    ) -> ModuleLayout.Edge? {
        let distances: [(ModuleLayout.Edge, CGFloat)] = [
            (.left, point.x - rect.minX),
            (.right, rect.maxX - point.x),
            (.top, point.y - rect.minY),
            (.bottom, rect.maxY - point.y)
        ]
        guard let nearest = distances.min(by: { $0.1 < $1.1 }), nearest.1 < reach else { return nil }
        return nearest.0
    }
}

extension CGRect {

    /// The strip along `edge` covering `share` of the rectangle.
    fileprivate func part(_ share: CGFloat, at edge: ModuleLayout.Edge) -> CGRect {
        switch edge {
        case .left: CGRect(x: minX, y: minY, width: width * share, height: height)
        case .right: CGRect(x: maxX - width * share, y: minY, width: width * share, height: height)
        case .top: CGRect(x: minX, y: minY, width: width, height: height * share)
        case .bottom: CGRect(x: minX, y: maxY - height * share, width: width, height: height * share)
        }
    }
}
