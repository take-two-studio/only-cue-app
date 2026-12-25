import Foundation

/// Everything persisted under `WorkspaceLayoutStore.storageKey`.
struct WorkspaceState: Equatable {
    /// The built-ins, then the user's own, as they were saved.
    var presets: [WorkspaceLayout]
    /// Workspaces rearranged since they were saved, by name.
    var changed: [String: WorkspaceLayout] = [:]
    /// The arrangement the frontmost window last had, so a brand-new window
    /// inherits it rather than the factory default (spec scope item 7). Its name
    /// is the workspace that window was using.
    var mostRecentLayout: WorkspaceLayout

    static let `default` = Self(presets: WorkspaceLayout.builtIns, mostRecentLayout: .default)

    func saved(_ name: String) -> WorkspaceLayout? { presets.first { $0.name == name } }

    /// How `name` was last left, or nil if there is no such workspace.
    func latest(_ name: String) -> WorkspaceLayout? { saved(name).map { changed[name] ?? $0 } }

    /// Whether a window showing `layout` differs from its saved workspace.
    func isChanged(_ layout: WorkspaceLayout) -> Bool { saved(layout.name).map { $0 != layout } ?? false }

    /// What a window that is opening should show instead of the layout it has
    /// `stored`, or nil if that is fine. Without a stored one, it looks like the
    /// last window did. One stored by the previous version may carry an outdated
    /// name, so unless it still matches that workspace, it joins the one that was
    /// selected.
    func startingLayout(forWindowStoring stored: String) -> WorkspaceLayout? {
        let data = Data(stored.utf8)
        guard let layout = try? JSONDecoder().decode(WorkspaceLayout.self, from: data) else { return mostRecentLayout }
        guard WorkspaceLayout.isFromPreviousVersion(data) else { return nil }
        let selected = mostRecentLayout.name
        let matchesOnlyItsOwn = saved(layout.name) == layout && saved(selected) != layout.renamed(selected)
        return matchesOnlyItsOwn ? layout : layout.renamed(selected)
    }

    /// Keeps `layout` as the latest state of the workspace it belongs to, unless
    /// that was deleted.
    fileprivate mutating func remember(_ layout: WorkspaceLayout) {
        guard saved(layout.name) != nil else { return }
        mostRecentLayout = layout
        changed[layout.name] = isChanged(layout) ? layout : nil
    }
}

extension WorkspaceState: Codable {

    private enum CodingKeys: String, CodingKey {
        case presets, changed, mostRecentLayout
        /// Stored before workspaces remembered changes.
        case selectedName
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        var own = try container.decode([WorkspaceLayout].self, forKey: .presets)
        own.removeAll { $0.name == WorkspaceLayout.defaultName }
        mostRecentLayout = try container.decode(WorkspaceLayout.self, forKey: .mostRecentLayout)

        if let changed = try container.decodeIfPresent([String: WorkspaceLayout].self, forKey: .changed) {
            presets = WorkspaceLayout.builtIns + own
            self.changed = changed.filter { name, _ in own.contains { $0.name == name } || WorkspaceLayout.isBuiltIn(name) }
        } else {
            var selected = try container.decodeIfPresent(String.self, forKey: .selectedName)
            // The user may already have a workspace with a new built-in's name.
            for index in own.indices where own[index].isBuiltIn {
                let name = Self.unusedName(basedOn: own[index].name, in: own)
                if selected == own[index].name { selected = name }
                own[index].name = name
            }
            presets = WorkspaceLayout.builtIns + own
            remember(mostRecentLayout.renamed(selected.flatMap(saved)?.name ?? WorkspaceLayout.defaultName))
        }
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(presets.filter { !$0.isBuiltIn }, forKey: .presets)
        try container.encode(changed, forKey: .changed)
        try container.encode(mostRecentLayout, forKey: .mostRecentLayout)
    }

    private static func unusedName(basedOn name: String, in presets: [WorkspaceLayout]) -> String {
        var number = 2
        while presets.contains(where: { $0.name == "\(name) \(number)" }) { number += 1 }
        return "\(name) \(number)"
    }
}

/// App-level workspace preset storage. Layout is the person's habit, not the
/// work's content, so it lives in `UserDefaults` and never in `ProjectModel` —
/// storing it in the document would dirty the file, enter the undo stack and
/// require a schema bump (spec decision 3).
///
/// Mirrors `LTCRoutingStore` / `KeymapStore` / `MIDIMapStore`: `shared`
/// singleton, injectable `UserDefaults` for tests, versioned JSON under one
/// key, `.default` on any decode failure.
@MainActor
final class WorkspaceLayoutStore: ObservableObject {

    static let storageKey = "workspaceLayout.v2"
    /// Where versions without movable modules keep theirs. Read when there is no
    /// v2 yet, and never written, so going back to such a version still works.
    static let legacyStorageKey = "workspaceLayout.v1"
    static let shared = WorkspaceLayoutStore()

    @Published private(set) var state: WorkspaceState

    private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        state = Self.stored(in: defaults)
    }

    private static func stored(in defaults: UserDefaults) -> WorkspaceState {
        decode(defaults.data(forKey: storageKey) ?? defaults.data(forKey: legacyStorageKey))
    }

    // MARK: - Mutations

    /// Saves `layout` as the workspace it is named after, adding it if it is new.
    /// Refused for a built-in.
    func save(_ layout: WorkspaceLayout) {
        guard !layout.isBuiltIn else { return }
        var next = state
        if let index = next.presets.firstIndex(where: { $0.name == layout.name }) {
            next.presets[index] = layout
        } else {
            next.presets.append(layout)
        }
        next.remember(layout)
        apply(next)
    }

    /// Refused for a built-in and for a name already in use.
    func rename(_ name: String, to newName: String) {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !WorkspaceLayout.isBuiltIn(name), !trimmed.isEmpty, state.saved(trimmed) == nil,
              let index = state.presets.firstIndex(where: { $0.name == name })
        else { return }

        var next = state
        next.presets[index].name = trimmed
        next.changed[trimmed] = next.changed.removeValue(forKey: name)?.renamed(trimmed)
        if next.mostRecentLayout.name == name { next.mostRecentLayout.name = trimmed }
        apply(next)
        // Open windows know their workspace by name.
        NotificationCenter.default.post(name: .workspaceRenamed, object: WorkspaceRename(from: name, to: trimmed))
    }

    /// Refused for a built-in. Windows using it keep their arrangement.
    func delete(_ name: String) {
        guard !WorkspaceLayout.isBuiltIn(name) else { return }
        var next = state
        next.presets.removeAll { $0.name == name }
        next.changed[name] = nil
        if next.mostRecentLayout.name == name {
            next.mostRecentLayout = next.latest(WorkspaceLayout.defaultName) ?? .default
        }
        apply(next)
    }

    /// Records a window's arrangement when it changes, so its workspace looks the
    /// same the next time it is chosen. The saved version is not touched.
    func recordLiveLayout(_ layout: WorkspaceLayout) {
        var next = state
        next.remember(layout)
        apply(next)
    }

    /// What a window showing `layout` should show after switching to the
    /// workspace `name`. If nothing is remembered for the one it leaves, for
    /// example because another window reset it, this window's arrangement is.
    /// Otherwise that is at least as recent, as every change is recorded.
    func leaving(_ layout: WorkspaceLayout, for name: String) -> WorkspaceLayout? {
        if state.changed[layout.name] == nil { recordLiveLayout(layout) }
        return state.latest(name)
    }

    func reload() {
        state = Self.stored(in: defaults)
    }

    // MARK: - Persistence

    private func apply(_ newState: WorkspaceState) {
        guard newState != state else { return }
        state = newState
        persist()
    }

    private func persist() {
        guard let data = try? JSONEncoder().encode(state) else { return }
        defaults.set(data, forKey: Self.storageKey)
    }

    static func decode(_ data: Data?) -> WorkspaceState {
        guard let data else { return .default }
        return (try? JSONDecoder().decode(WorkspaceState.self, from: data)) ?? .default
    }
}

/// What `.workspaceRenamed` carries.
struct WorkspaceRename {
    var from: String
    var to: String
}
