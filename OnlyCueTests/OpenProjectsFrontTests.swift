import AppKit
import XCTest
@testable import OnlyCue

/// Which project a menu command is for (#889).
@MainActor
final class OpenProjectsFrontTests: XCTestCase {

    private let first = CueListDocument()
    private let second = CueListDocument()
    private let firstWindow = OpenProjectsFrontTests.makeWindow()
    private let secondWindow = OpenProjectsFrontTests.makeWindow()
    private let settings = OpenProjectsFrontTests.makeWindow()

    override func setUp() async throws {
        OpenProjects.add(first, directory: nil, window: firstWindow)
        OpenProjects.add(second, directory: nil, window: secondWindow)
    }

    override func tearDown() async throws {
        OpenProjects.remove(ObjectIdentifier(first))
        OpenProjects.remove(ObjectIdentifier(second))
    }

    func test_theKeyWindowWins() {
        XCTAssertIdentical(OpenProjects.front(key: secondWindow, ordered: [firstWindow, secondWindow]), second)
    }

    func test_aSheetStandsForItsWindow() {
        let sheet = Self.makeWindow()
        secondWindow.beginSheet(sheet)
        defer { secondWindow.endSheet(sheet) }

        XCTAssertIdentical(OpenProjects.front(key: sheet, ordered: [firstWindow, secondWindow]), second)
    }

    func test_behindSettings_theFrontmostProjectWins() {
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow, firstWindow]), second)
    }

    func test_aClosedProjectIsPassedOver() {
        OpenProjects.remove(ObjectIdentifier(second))
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow, firstWindow]), first)
    }

    func test_withNoProjectOnScreen_thereIsNone() {
        XCTAssertNil(OpenProjects.front(key: settings, ordered: [settings]))
    }

    private static func makeWindow() -> NSWindow {
        let frame = NSRect(x: 0, y: 0, width: 200, height: 100)
        let window = NSWindow(contentRect: frame, styleMask: [.titled], backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        return window
    }
}
