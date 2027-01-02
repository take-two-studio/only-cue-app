import XCTest

final class MA2BatchSheetUITests: OnlyCueUITestCase {

    /// #765
    ///
    /// Given a document with an active clip
    /// When the user chooses File → Send to grandMA2…
    /// Then the batch sheet opens with its push button
    func test_sendToGrandMA2_opensTheBatchSheet() throws {
        let app = launchApp(seed: .setListActI)
        XCTAssertTrue(app.staticTexts["currentTimeReadout"].appears(within: 15), "the clip should load")

        app.menuBars.menuBarItems["File"].click()
        app.menuItems["Send to grandMA2…"].click()

        let sheet = app.descendants(matching: .any)["ma2BatchSheet"].firstMatch
        XCTAssertTrue(sheet.appears(within: 5), "the batch sheet should open")
        let push = app.descendants(matching: .any)["ma2BatchPushButton"].firstMatch
        XCTAssertTrue(push.appears(within: 3), "the sheet should offer its push button")
    }

    /// #954
    ///
    /// Given the batch sheet
    /// When the user types a name with a character that grandMA2 refuses, and leaves the field
    /// Then the field shows the name that will be sent
    /// And a second song with the same name brings up a warning, but can still be pushed
    func test_maName_showsWhatWillBeSent_andWarnsAboutASharedName() throws {
        let app = launchApp(seed: .setListActI)
        XCTAssertTrue(app.staticTexts["currentTimeReadout"].appears(within: 15), "the clip should load")
        app.menuBars.menuBarItems["File"].click()
        app.menuItems["Send to grandMA2…"].click()

        let names = app.textFields.matching(NSPredicate(format: "identifier BEGINSWITH 'ma2BatchName.'"))
        XCTAssertTrue(names.element(boundBy: 1).appears(within: 5), "each song should have an MA name")
        let warnings = app.descendants(matching: .any)["ma2BatchNameWarnings"].firstMatch
        XCTAssertFalse(warnings.exists, "the seeded songs have usable names")

        for index in 0...1 {
            let field = names.element(boundBy: index)
            field.click()
            field.typeKey("a", modifierFlags: .command)
            field.typeText("Rock & Roll\t")
            XCTAssertTrue(waitUntil(within: 3) { field.value as? String == "Rock Roll" }, "the field should show the name that will be sent")
        }

        let toggles = app.checkBoxes.matching(NSPredicate(format: "identifier BEGINSWITH 'ma2BatchRowToggle.'"))
        for index in 0...1 where toggles.element(boundBy: index).value as? Int != 1 {
            toggles.element(boundBy: index).click()
        }
        XCTAssertTrue(warnings.appears(within: 3), "two songs with one name should bring up a warning")
    }
}
