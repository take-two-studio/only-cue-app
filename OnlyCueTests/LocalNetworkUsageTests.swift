import XCTest
@testable import OnlyCue

/// macOS 15 asks before an app may receive broadcasts, and shows this text (#897).
final class LocalNetworkUsageTests: XCTestCase {

    private let key = "NSLocalNetworkUsageDescription"

    func test_infoPlist_explainsLocalNetworkUse() {
        XCTAssertNotNil(Bundle.main.object(forInfoDictionaryKey: key))
    }

    func test_explanation_isTranslated() throws {
        let path = try XCTUnwrap(Bundle.main.path(forResource: "zh-Hant", ofType: "lproj"))
        let translated = try XCTUnwrap(Bundle(path: path)).localizedString(forKey: key, value: "", table: "InfoPlist")
        XCTAssertTrue(translated.contains("區域網路"), translated)
    }
}
