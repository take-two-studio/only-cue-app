import AppKit
import XCTest

/// Shared base class for OnlyCue UI tests. Centralizes the launch sequence so
/// every behavioral test:
///
/// - starts from a clean `UserDefaults` slate (`--ui-test-reset`, consumed by
///   `UITestDefaultsResetHandler`) and ignores stale window/state restoration
///   (`-ApplePersistenceIgnoreState YES`),
/// - foregrounds robustly through `Foregrounding.activateRobustly` rather than a
///   bare `app.activate()`, which loses the window-server race on the
///   self-hosted runner,
/// - kills any leftover OnlyCue process before launching and terminates its own
///   instance in teardown, so leaked instances stop feeding "peer may have been
///   unloaded" crashes in later tests.
///
/// These were the per-launch state leaks, leaked instances, and foregrounding
/// races that made the suite intermittently red and green on re-run (#603).
/// Behavioral tests subclass this and call `launchApp(seed:)`.
class OnlyCueUITestCase: XCTestCase {

    /// The app's real bundle identifier. Note: several tests historically killed
    /// stale instances using `chienchuanw.OnlyCue` (missing the `com.` prefix),
    /// which matched nothing — consolidating here fixes that silently.
    static let bundleIdentifier = "com.chienchuanw.OnlyCue"

    /// The app launched by `launchApp(...)`, terminated automatically in teardown.
    private(set) var app: XCUIApplication?

    override func setUpWithError() throws {
        continueAfterFailure = false
        // XCUIApplication occasionally attaches to an already-running instance
        // instead of forking a fresh one, leaving a stale seeded document in the
        // AX tree. Force-terminate any survivor before launching.
        let leftovers = NSRunningApplication.runningApplications(withBundleIdentifier: Self.bundleIdentifier)
        // Read before they quit: it turns into -1, which `kill` takes for every process.
        let pids = leftovers.map(\.processIdentifier).filter { $0 > 0 }
        leftovers.forEach { $0.forceTerminate() }
        XCTAssertTrue(
            waitUntil(within: 5) { pids.allSatisfy { kill($0, 0) != 0 } },
            "a copy of OnlyCue from before this test would not quit"
        )
    }

    /// Not `forceTerminate()`: XCTest takes that for a crash and spends about 20 s
    /// looking for a report.
    override func tearDownWithError() throws {
        app?.terminate()
        app = nil
    }

    /// Launch OnlyCue with hermetic defaults and robust foregrounding.
    ///
    /// - Parameters:
    ///   - seed: optional seed document to open at launch.
    ///   - extraArguments: additional launch arguments (e.g. appearance overrides).
    /// - Returns: the launched app, also stored in `app` for teardown.
    @discardableResult
    func launchApp(
        seed: SeedKey? = nil,
        extraArguments: [String] = []
    ) -> XCUIApplication {
        let app = XCUIApplication()
        // --ui-test-reset wipes persisted defaults to a clean slate; that resets
        // the first-launch flag to its show-the-sheet default, so suppress the
        // sheet explicitly or it covers the document under test (#603).
        app.launchArguments += [
            "--ui-test-reset",
            "--ui-test-first-launch=suppress",
            "-ApplePersistenceIgnoreState", "YES"
        ]
        // Queries and assertions quote the English source strings, so the Mac's
        // own language must not leak in. A test about localization overrides it.
        // Before the seed: AppKit pairs up dashed arguments, and after an unpaired one
        // it takes "(en)" for a document to open and shows an error over the window.
        if !extraArguments.contains("-AppleLanguages") {
            app.launchArguments += ["-AppleLanguages", "(en)"]
        }
        if let seed {
            app.launchArguments.append(seed.launchArgument)
        }
        app.launchArguments += extraArguments
        app.launch()
        // Best-effort foreground nudge via AppKit. We deliberately do NOT call
        // XCUIApplication.activate() here: on the self-hosted runner it records a
        // hard "Failed to activate application" failure whenever the GUI session
        // can't foreground (e.g. a locked screen), and with
        // continueAfterFailure=false that aborts the test before any retry.
        // NSRunningApplication.activate is best-effort and never fails the test;
        // launch() already foregrounds in a healthy, unlocked session (#605).
        for running in NSRunningApplication.runningApplications(
            withBundleIdentifier: Self.bundleIdentifier
        ) {
            running.activate(options: [.activateAllWindows])
        }
        self.app = app
        return app
    }

    /// Right-clicks `element` and waits for `probe` to appear, falling back to a
    /// coordinate-based right-click at the element's center — the headless CI
    /// hit-test path where `XCUIElement.rightClick()` alone does not land.
    /// Throws `XCTSkip` if neither surfaces the menu.
    ///
    /// Deliberately does no click/select warm-up of its own: a caller that has
    /// built up a multi-row selection would have it collapsed by one. Callers
    /// that want the warm-up do it themselves before calling.
    ///
    /// - Parameter probe: a menu item the caller knows the menu contains, used
    ///   purely as the "did the menu open" signal. Prefer a long-standing item
    ///   over the one under test, so a *missing* item reads as a real failure
    ///   rather than as "the menu never opened".
    func openContextMenu(on element: XCUIElement, probe: XCUIElement, describedAs what: String) throws {
        element.rightClick()
        if probe.appears(within: 2) { return }

        let coord = element.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        coord.rightClick()
        if probe.appears(within: 2) { return }

        throw XCTSkip("Right-click did not surface the \(what) on this host (known CI hit-test flake).")
    }

    /// Waits for the seeded document window (`UITestSeedHandler` writes it as
    /// `seed-<UUID>.cuelist`). State restoration is disabled at launch, but
    /// scoping queries to this window still guards against any stray document.
    func waitForSeedWindow(in app: XCUIApplication) throws -> XCUIElement {
        try waitForWindow(in: app) { $0.hasPrefix("seed-") }
    }

    /// Waits for the waveform to show. The transport and the cues come from the
    /// document, so they are there before the player has opened the file, and opening
    /// it puts the playhead back to zero. The app shows no sign of that itself; the
    /// waveform, read from the same file in a task of its own, is the closest one.
    func waitForMedia(in app: XCUIApplication) {
        let playhead = app.descendants(matching: .any)["playheadOverlay"].firstMatch
        XCTAssertTrue(playhead.appears(within: 15), "the waveform should load")
    }

    /// Waits for a window whose title matches.
    func waitForWindow(in app: XCUIApplication, titled matches: (String) -> Bool) throws -> XCUIElement {
        var window: XCUIElement?
        _ = waitUntil(within: 15) {
            window = app.windows.allElementsBoundByIndex.first { matches($0.title) }
            return window != nil
        }
        guard let window else { throw XCTestError(.failureWhileWaiting) }
        return window
    }
}
