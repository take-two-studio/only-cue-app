import CoreGraphics

/// How workspaces were stored before modules could be moved (#714). Only read,
/// to carry saved workspaces over: see `arrangement(for:)`.
struct PaneLayout: Codable, Equatable {

    var sidebarWidth: CGFloat
    var isSidebarCollapsed: Bool
    var inspectorWidth: CGFloat
    var isInspectorCollapsed: Bool

    static let `default` = Self(
        sidebarWidth: 240,
        isSidebarCollapsed: false,
        inspectorWidth: 360,
        isInspectorCollapsed: false
    )
}
