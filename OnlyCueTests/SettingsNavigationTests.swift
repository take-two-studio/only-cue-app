import XCTest
@testable import OnlyCue

/// #898 — Settings reopens where the user left it, also after a relaunch.
@MainActor
final class SettingsNavigationTests: XCTestCase {

    func test_theLastTab_isRemembered() throws {
        let name = "SettingsNavigationTests"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        defer { defaults.removePersistentDomain(forName: name) }
        XCTAssertEqual(SettingsNavigation(defaults: defaults).tab, .general)
        SettingsNavigation(defaults: defaults).tab = .audio
        XCTAssertEqual(SettingsNavigation(defaults: defaults).tab, .audio)
    }
}
