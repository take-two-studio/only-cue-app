import XCTest
@testable import OnlyCue

/// The cue list's columns have to fit in the narrowest the module can get, or
/// they would be cut off (#297).
final class CueListPaneMinWidthTests: XCTestCase {

    private let moduleMinimum = ModuleKind.cues.minimumSize.width

    func test_headerFitsTheModulesMinimumWidth() {
        XCTAssertLessThanOrEqual(CueListLayout.headerMinimumWidth, moduleMinimum)
    }

    func test_columnsCanCompressBelowTheirDefaults() {
        let floor = CueListColumnWidths.numberRange.lowerBound
            + CueListColumnWidths.fadeRange.lowerBound
            + CueListColumnWidths.infoRange.lowerBound
        let defaults = CueListColumnWidths.numberDefault
            + CueListColumnWidths.fadeDefault
            + CueListColumnWidths.infoDefault
        XCTAssertLessThan(floor, defaults)
    }
}
