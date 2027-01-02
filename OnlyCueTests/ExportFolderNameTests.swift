import XCTest
@testable import OnlyCue

/// The folder name that the bundle and PotPlayer exports suggest (#889).
final class ExportFolderNameTests: XCTestCase {

    func test_savedProject_suggestsItsFileName() {
        let url = URL(fileURLWithPath: "/shows/My Show v1.2.cuelist")
        XCTAssertEqual(ExportFolder.suggestedName(projectName: "", documentURL: url), "My Show v1.2")
        XCTAssertEqual(ExportFolder.suggestedName(projectName: "Old name", documentURL: url), "My Show v1.2")
    }

    func test_unsavedProject_suggestsItsNameOrUntitled() {
        XCTAssertEqual(ExportFolder.suggestedName(projectName: "Gala", documentURL: nil), "Gala")
        XCTAssertEqual(ExportFolder.suggestedName(projectName: "", documentURL: nil), String(localized: "Untitled"))
    }
}
