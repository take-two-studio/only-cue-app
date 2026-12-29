import XCTest

final class MenuBarReorganizationUITests: OnlyCueUITestCase {

    /// Given an open document
    /// Then every menu offers its own items, in the expected order
    /// And none of the items that moved elsewhere
    func test_menus_offerTheirItems() throws {
        let app = launchSeeded()
        _ = try waitForSeedWindow(in: app)

        inMenu("File", of: app, check: checkFileMenu)

        inMenu("Cue", of: app) { menu in
            for title in [
                "Duplicate at Playhead", "Nudge Back", "Nudge Forward",
                "Snap to Playhead", "Snap to Nearest Beat", "Snap to Nearest Bar"
            ] {
                XCTAssertTrue(menu.menuItems[title].appears(within: 3), "the Cue menu should offer '\(title)'")
            }
        }

        inMenu("Playback", of: app) { menu in
            for title in ["Pause at Each Cue", "Speed Up", "Slow Down", "Reset Speed"] {
                XCTAssertTrue(menu.menuItems[title].appears(within: 3), "the Playback menu should offer '\(title)'")
            }
        }

        inMenu("View", of: app) { menu in
            XCTAssertTrue(menu.menuItems["Zoom In Horizontally"].appears(within: 3))
            // Vertical zoom removed in #622 — on normalized peaks it only clipped
            // the envelope flat; the menu must no longer offer it.
            for title in [
                "Zoom In Vertically", "Actual Vertical Size", "Zoom In",
                "Snap to Playhead", "Snap Selected Cue to Playhead", "Pause at Each Cue"
            ] {
                XCTAssertFalse(menu.menuItems[title].exists, "the View menu should not offer '\(title)'")
            }
        }

        inMenu("Tools", of: app) { menu in
            for title in [
                "Manage Types…", "Edit Note Overlay Appearance…", "OSC Monitor…",
                "MIDI Monitor…", "MSC Monitor…", "Timecode Settings…"
            ] {
                XCTAssertTrue(menu.menuItems[title].appears(within: 3), "the Tools menu should offer '\(title)'")
            }
        }
    }

    private func checkFileMenu(_ menu: XCUIElement) {
        // #707 moved these from `after: .newItem` to `after: .saveItem`. Reordering
        // a menu is exactly the change that silently drops an item, so pin the full
        // set by name as well as the order below.
        for title in [
            "New from Template…",
            "Import Media…",
            "Export Cues…",
            "Export Bundle…",
            "Export PotPlayer Bookmarks…",
            "Send to grandMA2…",
            "Export grandMA2 plugin…",
            "Save Template As…",
            "Load Template…"
        ] {
            XCTAssertTrue(menu.menuItems[title].appears(within: 3), "'\(title)' must survive the File-menu reorder (#707)")
        }

        // After the items above, so the menu is known to be filled in.
        // The Welcome window still opens on a no-document launch and on dock
        // reopen; only the redundant File-menu button was removed (#624).
        XCTAssertFalse(
            menu.menuItems["Welcome to OnlyCue"].exists,
            "the File menu must no longer offer 'Welcome to OnlyCue' (#624)"
        )

        // The HIG File-menu order (#707). `Save As…` is supplied by `DocumentGroup`,
        // but OnlyCue's import/export block used to push every standard document
        // command below nine custom items — users concluded the app had no Save As.
        // Asserted by frame rather than index, because the standard items are
        // AppKit-injected and don't appear in any list SwiftUI controls.
        XCTAssertTrue(menu.menuItems["Save As…"].exists, "DocumentGroup must supply Save As…")
        XCTAssertTrue(menu.menuItems["Open…"].exists)
        XCTAssertLessThan(
            menu.menuItems["Save As…"].frame.minY,
            menu.menuItems["Import Media…"].frame.minY,
            "'Save As…' must sit above OnlyCue's import/export block, not below it (#707)"
        )
        // Document *creation* stays beside New, above Open… — it is a New verb,
        // not part of the block that moved down.
        XCTAssertLessThan(
            menu.menuItems["New from Template…"].frame.minY,
            menu.menuItems["Open…"].frame.minY,
            "'New from Template…' must stay beside New, above 'Open…' (#707)"
        )
    }

    /// Opens a menu, runs `check` on that menu alone (an app-wide query would also
    /// match the same title in another menu), and closes it again.
    private func inMenu(_ title: String, of app: XCUIApplication, check: (XCUIElement) -> Void) {
        XCTContext.runActivity(named: "\(title) menu") { _ in
            let barItem = app.menuBars.menuBarItems[title]
            XCTAssertTrue(barItem.appears(within: 5))
            barItem.click()
            let menu = barItem.menus.firstMatch
            XCTAssertTrue(menu.appears(within: 3))
            check(menu)
            app.typeKey(.escape, modifierFlags: [])
        }
    }

    func test_viewMenuToggles_useShowHideVerb_andFlipOnClick() throws {
        let app = launchSeeded()
        _ = try waitForSeedWindow(in: app)

        let viewBarItem = app.menuBars.menuBarItems["View"]
        XCTAssertTrue(viewBarItem.appears(within: 5))
        viewBarItem.click()

        let viewMenu = viewBarItem.menus.firstMatch
        XCTAssertTrue(viewMenu.appears(within: 3))

        // Don't assume the initial state: these flags are @AppStorage-backed,
        // so they persist across runs (and are shared with the developer's
        // real app usage locally). Each toggle must simply offer exactly one
        // of its Show/Hide verbs — never both, never neither.
        for label in ["Notes Overlay", "Timeline Breakdown", "Tempo Grid"] {
            let show = viewMenu.menuItems["Show \(label)"].exists
            let hide = viewMenu.menuItems["Hide \(label)"].exists
            XCTAssertTrue(show != hide, "'\(label)' must offer exactly one verb (show=\(show) hide=\(hide)).")
        }

        // Flip Tempo Grid from whatever state it's in; the verb must invert.
        // ("Show" present => currently hidden; clicking it shows the grid.)
        let startedHidden = viewMenu.menuItems["Show Tempo Grid"].exists
        let clickedVerb = startedHidden ? "Show Tempo Grid" : "Hide Tempo Grid"
        let flippedVerb = startedHidden ? "Hide Tempo Grid" : "Show Tempo Grid"
        viewMenu.menuItems[clickedVerb].click()

        viewBarItem.click()
        let viewMenu2 = viewBarItem.menus.firstMatch
        XCTAssertTrue(viewMenu2.appears(within: 3))
        XCTAssertTrue(viewMenu2.menuItems[flippedVerb].appears(within: 3), "Tempo Grid verb must flip to '\(flippedVerb)'.")
        XCTAssertTrue(viewMenu2.menuItems[clickedVerb].disappears(within: 3))

        // Restore the original state so this toggle doesn't leak into later
        // tests / runs — the leakage that made this test brittle (#378).
        viewMenu2.menuItems[flippedVerb].click()
        app.typeKey(.escape, modifierFlags: [])
    }

    func test_autoScrollWaveform_isInViewMenu_andClickable() throws {
        // The Auto-Scroll Waveform item (#532) is a checkmark toggle, but the
        // checkmark state is NOT exposed to XCUITest (neither `value` nor
        // `isSelected` reflects it for a SwiftUI menu item), so this smoke-checks
        // the menu wiring — the item is present and a click round-trips without
        // error. The flip + auto-follow gating are unit-tested in
        // `WaveformZoomControllerTests`.
        let app = launchSeeded()
        _ = try waitForSeedWindow(in: app)

        let viewBarItem = app.menuBars.menuBarItems["View"]
        XCTAssertTrue(viewBarItem.appears(within: 5))
        viewBarItem.click()

        let item = viewBarItem.menus.firstMatch.menuItems["Auto-Scroll Waveform"]
        XCTAssertTrue(item.appears(within: 3), "View menu exposes the Auto-Scroll Waveform toggle")
        XCTAssertTrue(item.isHittable, "the toggle is clickable")
        item.click() // toggles the persisted preference

        // Reopen and click again to restore the original state (so the toggle
        // doesn't leak across runs) and confirm the item survives a round-trip.
        viewBarItem.click()
        let item2 = viewBarItem.menus.firstMatch.menuItems["Auto-Scroll Waveform"]
        XCTAssertTrue(item2.appears(within: 3), "the toggle remains in the menu after clicking")
        item2.click()
        app.typeKey(.escape, modifierFlags: [])
    }

    private func launchSeeded() -> XCUIApplication {
        launchApp(seed: .threeCuesAt1And3And6)
    }
}
