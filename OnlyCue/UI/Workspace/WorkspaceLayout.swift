import Foundation

/// A named arrangement of modules for every editor mode.
struct WorkspaceLayout: Equatable, Identifiable {

    var name: String

    /// One entry per window. Only the document window exists so far. It is a
    /// list so that modules can move to windows of their own later without
    /// converting saved workspaces.
    private var windows: [WindowLayout]

    var id: String { name }

    static let defaultName = "Default"
    static let `default` = Self(name: defaultName)

    static let fullWidthWaveform = Self(
        name: "Full-Width Waveform",
        arrangements: Dictionary(uniqueKeysWithValues: EditorMode.allCases.map { ($0, .fullWidthWaveform(for: $0)) })
    )

    /// These can be neither renamed, deleted nor saved over.
    static let builtIns = [`default`, fullWidthWaveform]

    static func isBuiltIn(_ name: String) -> Bool { builtIns.contains { $0.name == name } }

    var isBuiltIn: Bool { Self.isBuiltIn(name) }

    /// The name to show. `name` identifies the workspace, so it stays in English.
    var title: String {
        switch name {
        case Self.defaultName: String(localized: "Default")
        case Self.fullWidthWaveform.name: String(localized: "Full-Width Waveform")
        default: name
        }
    }

    func renamed(_ name: String) -> Self {
        var copy = self
        copy.name = name
        return copy
    }

    init(name: String, arrangements: [EditorMode: ModuleArrangement] = [:]) {
        self.name = name
        windows = [WindowLayout()]
        for mode in EditorMode.allCases {
            self[mode] = arrangements[mode] ?? .standard(for: mode)
        }
    }

    /// Every mode arranged the way `mode` is.
    func usingEverywhere(_ mode: EditorMode) -> Self {
        Self(name: name, arrangements: Dictionary(uniqueKeysWithValues: EditorMode.allCases.map { ($0, self[mode]) }))
    }

    subscript(mode: EditorMode) -> ModuleArrangement {
        get { windows.first?.modes[mode.rawValue] ?? .standard(for: mode) }
        set {
            if windows.isEmpty { windows = [WindowLayout()] }
            windows[0].modes[mode.rawValue] = newValue
        }
    }
}

/// Keyed by `EditorMode.rawValue`, because `JSONEncoder` writes a dictionary
/// with any other kind of key as a flat array.
private struct WindowLayout: Codable, Equatable {

    var modes: [String: ModuleArrangement] = [:]

    init() {}

    /// Skips what this version can't draw, so one bad mode doesn't cost the
    /// user the others.
    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        modes = try container.decode([String: Readable].self, forKey: .modes)
            .compactMapValues(\.arrangement)
            .filter { $0.value.isValid }
    }

    private struct Readable: Decodable {
        let arrangement: ModuleArrangement?

        init(from decoder: Decoder) throws {
            arrangement = try? ModuleArrangement(from: decoder)
        }
    }
}

extension WorkspaceLayout: Codable {

    private enum CodingKeys: String, CodingKey {
        case name, windows
        /// How arrangements were stored before modules could be moved.
        case layoutsByMode
    }

    /// Whether `data` was stored before modules could be moved.
    static func isFromPreviousVersion(_ data: Data) -> Bool {
        let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        return object?[CodingKeys.layoutsByMode.rawValue] != nil
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        name = try container.decode(String.self, forKey: .name)
        if let panes = try container.decodeIfPresent([String: PaneLayout].self, forKey: .layoutsByMode) {
            windows = [WindowLayout()]
            for mode in EditorMode.allCases {
                self[mode] = (panes[mode.rawValue] ?? .default).arrangement(for: mode)
            }
        } else {
            windows = try container.decode([WindowLayout].self, forKey: .windows)
        }
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(name, forKey: .name)
        try container.encode(windows, forKey: .windows)
    }
}
