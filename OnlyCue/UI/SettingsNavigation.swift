import Foundation
import Observation

/// The selected Settings tab, so a button elsewhere can open the right one.
/// Remembered across launches, as `TabView` does without a selection binding.
@MainActor
@Observable
final class SettingsNavigation {

    enum Tab: String {
        case general, audio, keyboard, osc, midi, grandMA2
    }

    static let shared = SettingsNavigation()

    private static let key = "settingsTab"

    var tab: Tab {
        didSet { defaults.set(tab.rawValue, forKey: Self.key) }
    }

    @ObservationIgnored private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        tab = defaults.string(forKey: Self.key).flatMap(Tab.init) ?? .general
    }
}
