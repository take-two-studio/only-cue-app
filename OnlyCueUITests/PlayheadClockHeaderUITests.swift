import XCTest

final class PlayheadClockHeaderUITests: OnlyCueUITestCase {

    /// Given a document with cues
    /// Then the clock sits above the cue list (#293) and reads as SMPTE timecode
    /// And it stays there when a cue is selected
    func test_clock_sitsAboveTheList_readsAsSMPTE_andStaysWhenACueIsSelected() throws {
        let app = launchApp(seed: .threeCuesAt1And3And6)
        let window = try waitForSeedWindow(in: app)

        // Scope to .staticText: the clock view wraps its Text in a VStack with
        // `.accessibilityElement(children: .contain)`, so a `.any` descendant
        // query returns the container (whose .label is empty), not the Text.
        let clock = window.descendants(matching: .staticText)
            .matching(identifier: "playheadClock").firstMatch
        XCTAssertTrue(clock.waitForExistence(timeout: 15))
        let firstRow = window.descendants(matching: .any)
            .matching(NSPredicate(format: "identifier BEGINSWITH 'cueRow-'"))
            .firstMatch
        XCTAssertTrue(firstRow.waitForExistence(timeout: 15), "First cue row should appear")

        XCTContext.runActivity(named: "The clock sits above the list") { _ in
            // Small tolerance for sub-pixel rendering and divider spacing.
            let tolerance: CGFloat = 2
            XCTAssertLessThanOrEqual(
                clock.frame.maxY,
                firstRow.frame.minY + tolerance,
                "Clock (maxY=\(clock.frame.maxY)) should render above row (minY=\(firstRow.frame.minY))."
            )
        }

        XCTContext.runActivity(named: "The clock reads as SMPTE timecode") { _ in
            let text = clock.label.isEmpty ? (clock.value as? String ?? "") : clock.label
            XCTAssertNotNil(
                text.range(of: #"^\d{2}:\d{2}:\d{2}[:;]\d{2}$"#, options: .regularExpression),
                "expected HH:MM:SS:FF (or ;FF) form, got label='\(clock.label)' value='\(clock.value ?? "nil")'"
            )
        }

        XCTContext.runActivity(named: "The clock stays when a cue is selected") { _ in
            firstRow.coordinate(withNormalizedOffset: .init(dx: 0.5, dy: 0.5)).click()
            XCTAssertTrue(
                clock.waitForExistence(timeout: 5),
                "playheadClock should remain visible when a cue is selected."
            )
        }
    }
}
