import AppKit
import SwiftUI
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

    private let firstMiniPlayer = MiniPlayerController()

    override func setUp() async throws {
        OpenProjects.add(first, directory: nil, window: firstWindow, miniPlayer: firstMiniPlayer)
        OpenProjects.add(second, directory: nil, window: secondWindow)
        // Not on screen, so the tests that don't say otherwise have no project used last.
        OpenProjects.windowBecameKey(firstWindow)
    }

    override func tearDown() async throws {
        OpenProjects.remove(ObjectIdentifier(first))
        OpenProjects.remove(ObjectIdentifier(second))
        firstMiniPlayer.close()
        secondWindow.orderOut(nil)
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

    func test_aMiniPlayerStandsForItsProject_alsoBehindSettings() {
        firstMiniPlayer.show(rootView: EmptyView(), title: "First", autosaveName: "OpenProjectsFrontTests")
        let panel = firstMiniPlayer.configuredPanel
        XCTAssertIdentical(OpenProjects.front(key: panel, ordered: [secondWindow]), first)

        OpenProjects.windowBecameKey(panel)
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow]), first)
    }

    func test_theProjectUsedLast_givesWayToOneOnScreen() {
        secondWindow.orderFront(nil)
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow]), second)
    }

    func test_withNoProjectOnScreen_onlyASingleOneIsMeant() {
        XCTAssertNil(OpenProjects.front(key: settings, ordered: [settings]))
        OpenProjects.remove(ObjectIdentifier(second))
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings]), first)
    }

    func test_aCommandReachesOnlyTheDocumentItNames_withItsSong() {
        let song = UUID()
        let arrived = expectation(forNotification: .sendToMA2Requested, object: nil) { command in
            command.object as? UUID == song && MenuCommand.isFor(self.first, command) && !MenuCommand.isFor(self.second, command)
                && !MenuCommand.isFor(nil, command)
        }
        MenuCommand.send(.sendToMA2Requested, object: song, to: first)
        wait(for: [arrived], timeout: 1)
    }

    func test_behindSettings_theFrontmostProjectWins() {
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow, firstWindow]), second)
    }

    func test_aClosedProjectIsPassedOver() {
        OpenProjects.remove(ObjectIdentifier(second))
        XCTAssertIdentical(OpenProjects.front(key: settings, ordered: [settings, secondWindow, firstWindow]), first)
    }

    private static func makeWindow() -> NSWindow {
        let frame = NSRect(x: 0, y: 0, width: 200, height: 100)
        let window = NSWindow(contentRect: frame, styleMask: [.titled], backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        return window
    }
}
