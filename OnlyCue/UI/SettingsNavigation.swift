import Observation

/// The selected Settings tab, so a button elsewhere can open the right one.
@MainActor
@Observable
final class SettingsNavigation {

    enum Tab: Hashable {
        case general, audio, keyboard, osc, midi, grandMA2
    }

    static let shared = SettingsNavigation()

    var tab = Tab.general
}
