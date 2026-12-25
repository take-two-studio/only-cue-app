import CoreGraphics

/// Stored as `{"tabs": …}` or `{"split": …}`. Written out by hand because the
/// synthesized form for enums nests everything under `_0`.
extension ModuleLayout: Codable {

    private enum CodingKeys: String, CodingKey {
        case tabs, split
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        if let group = try container.decodeIfPresent(TabGroup.self, forKey: .tabs) {
            self = .tabs(group)
        } else {
            self = .split(try container.decode(Split.self, forKey: .split))
        }
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        switch self {
        case .tabs(let group): try container.encode(group, forKey: .tabs)
        case .split(let split): try container.encode(split, forKey: .split)
        }
    }

    /// Whether a decoded layout can be used. Stored data may have been edited by
    /// hand or written by a newer version.
    var isValid: Bool {
        let modules = modules
        return !modules.isEmpty && Set(modules).count == modules.count && hasUsableNodes
    }

    private var hasUsableNodes: Bool {
        switch self {
        case .tabs(let group):
            group.modules.contains(group.front) && (group.modules.count == 1 || group.modules.allSatisfy(\.allowsTabs))
        case .split(let split):
            split.children.count > 1
                && split.children.allSatisfy { $0.share.isFinite && $0.share > 0 && $0.node.hasUsableNodes }
        }
    }
}
