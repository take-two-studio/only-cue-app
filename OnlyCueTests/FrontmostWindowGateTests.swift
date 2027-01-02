import XCTest
@testable import OnlyCue

final class FrontmostWindowGateTests: XCTestCase {

    func test_singleWindow_alwaysHandles() {
        // With one window open, `isKeyWindow` can be false transiently (a sheet
        // or a panel has key). Refusing then would make the menu look broken.
        XCTAssertTrue(WindowScope.shouldHandle(isFrontmost: false, openWindowCount: 1))
        XCTAssertTrue(WindowScope.shouldHandle(isFrontmost: true, openWindowCount: 1))
    }

    func test_multipleWindows_onlyTheFrontmostHandles() {
        XCTAssertTrue(WindowScope.shouldHandle(isFrontmost: true, openWindowCount: 2))
        XCTAssertFalse(WindowScope.shouldHandle(isFrontmost: false, openWindowCount: 2))
    }

    @MainActor
    func test_openDocumentCount_includesDocumentsThatAreNotOnScreen() {
        // A minimized document still receives the commands. If it were left out,
        // it would look like the only document and be edited out of sight.
        let controller = NSDocumentController.shared
        let before = WindowScope.openDocumentCount
        let document = NSDocument()
        controller.addDocument(document)
        defer { controller.removeDocument(document) }

        XCTAssertEqual(WindowScope.openDocumentCount, before + 1)
    }

    func test_zeroWindows_doesNotHandle() {
        XCTAssertFalse(WindowScope.shouldHandle(isFrontmost: false, openWindowCount: 0))
    }

    // MARK: - Commands from a window (#889)

    @MainActor
    func test_commandFromTheMenuBar_goesToTheDocumentInFront() {
        let note = Notification(name: .sendToMA2Requested)
        let document = CueListDocument()

        XCTAssertTrue(WindowScope.shouldHandle(note, in: document, isFrontmost: true, openWindowCount: 2))
        XCTAssertFalse(WindowScope.shouldHandle(note, in: document, isFrontmost: false, openWindowCount: 2))
    }

    @MainActor
    func test_commandFromASongsMenu_goesToTheDocumentOfThatSong() {
        // Right-clicking a song in the window behind does not bring it forward.
        let clicked = CueListDocument()
        let inFront = CueListDocument()
        let note = WindowScope.command(.sendToMA2Requested, itemID: UUID(), from: clicked)

        XCTAssertTrue(WindowScope.shouldHandle(note, in: clicked, isFrontmost: false, openWindowCount: 2))
        XCTAssertFalse(WindowScope.shouldHandle(note, in: inFront, isFrontmost: true, openWindowCount: 2))
    }
}
