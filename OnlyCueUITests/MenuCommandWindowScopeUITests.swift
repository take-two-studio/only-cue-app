import XCTest

/// #889: a menu command acts on the document in front, and on no other.
final class MenuCommandWindowScopeUITests: OnlyCueUITestCase {

    /// Given two open documents
    /// When a menu command is chosen
    /// Then only the document in front opens its sheet
    func test_menuCommand_opensASheetOnlyInTheDocumentInFront() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let behind = try waitForSeedWindow(in: app).title
        openSecondDocument(in: app)

        for (menu, item) in [
            ("File", "Export Cues…"), ("File", "Send to grandMA2…"),
            ("Tools", "Manage Types…"), ("Tools", "Edit Note Overlay Appearance…"),
            ("Tools", "OSC Monitor…"), ("Tools", "MIDI Monitor…"), ("Tools", "Timecode Settings…")
        ] {
            choose(item, in: menu, of: app)
            XCTAssertTrue(app.sheets.firstMatch.appears(within: 5), "'\(item)' should open a sheet")
            XCTAssertTrue(
                holds(for: 1) { app.sheets.count == 1 && !app.windows[behind].sheets.firstMatch.exists },
                "'\(item)' must not open a sheet in the document behind"
            )
            app.typeKey(.escape, modifierFlags: [])
            XCTAssertTrue(app.sheets.firstMatch.disappears(within: 5), "Escape should close '\(item)'")
        }
    }

    /// Given two open documents
    /// When Export Bundle is chosen and cancelled
    /// Then no second save panel follows for the other document
    func test_exportBundle_asksOnce() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        _ = try waitForSeedWindow(in: app)
        openSecondDocument(in: app)

        choose("Export Bundle…", in: "File", of: app)
        let panel = app.descendants(matching: .any)["save-panel"].firstMatch
        XCTAssertTrue(panel.appears(within: 10), "the save panel should open")
        app.typeKey(.escape, modifierFlags: [])

        XCTAssertTrue(panel.disappears(within: 5), "the save panel should close")
        XCTAssertTrue(panel.staysAbsent(for: 2), "the other document must not ask as well")
    }

    /// Given two open documents, and the Mini Player or Settings has the keyboard
    /// When a menu command is chosen
    /// Then the document that was last in front still opens its sheet
    func test_menuCommand_worksWhileAnotherWindowHasTheKeyboard() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let behind = try waitForSeedWindow(in: app).title
        openSecondDocument(in: app)

        func checkManageTypes(while what: String) {
            choose("Manage Types…", in: "Tools", of: app)
            XCTAssertTrue(app.sheets.firstMatch.appears(within: 5), "the sheet should open while \(what) has the keyboard")
            XCTAssertFalse(app.windows[behind].sheets.firstMatch.exists, "the document behind must not open it")
            // The title row: the keyboard goes to the sheet, and no type is changed.
            app.sheets.firstMatch.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0)).withOffset(CGVector(dx: 0, dy: 8)).click()
            app.typeKey(.escape, modifierFlags: [])
            XCTAssertTrue(app.sheets.firstMatch.disappears(within: 5), "Escape should close the sheet")
        }

        app.typeKey("m", modifierFlags: [.command, .option])
        let panel = app.windows.containing(.any, identifier: "miniPlayerBar").firstMatch
        XCTAssertTrue(panel.appears(within: 5), "the Mini Player should open")
        panel.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0)).withOffset(CGVector(dx: 0, dy: 8)).click()
        checkManageTypes(while: "the Mini Player")

        XCTAssertTrue(SettingsWindowFinder.open(in: app, above: app.windows.count), "Settings should open")
        checkManageTypes(while: "Settings")
    }

    private func openSecondDocument(in app: XCUIApplication) {
        let before = app.windows.count
        app.typeKey("n", modifierFlags: .command)
        XCTAssertTrue(waitUntil(within: 10) { app.windows.count > before }, "Command-N should open a second document")
        Thread.sleep(forTimeInterval: 0.5)
    }

    private func choose(_ item: String, in menu: String, of app: XCUIApplication) {
        let menuBarItem = app.menuBars.menuBarItems[menu]
        menuBarItem.click()
        menuBarItem.menuItems[item].click()
    }
}
