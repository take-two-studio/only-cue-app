import XCTest

final class MA2BatchSheetUITests: OnlyCueUITestCase {

    /// #765
    ///
    /// Given a document with an active clip
    /// When the user chooses File → Send to grandMA2…
    /// Then the batch sheet opens with its push button
    func test_sendToGrandMA2_opensTheBatchSheet() throws {
        let app = launchApp(seed: .setListActI)
        XCTAssertTrue(app.staticTexts["currentTimeReadout"].waitForExistence(timeout: 15), "the clip should load")

        app.menuBars.menuBarItems["File"].click()
        app.menuItems["Send to grandMA2…"].click()

        let sheet = app.descendants(matching: .any)["ma2BatchSheet"].firstMatch
        XCTAssertTrue(sheet.waitForExistence(timeout: 5), "the batch sheet should open")
        let push = app.descendants(matching: .any)["ma2BatchPushButton"].firstMatch
        XCTAssertTrue(push.waitForExistence(timeout: 3), "the sheet should offer its push button")
    }
}
