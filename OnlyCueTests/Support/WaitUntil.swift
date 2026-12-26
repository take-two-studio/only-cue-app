import XCTest

extension XCTestCase {
    /// Polls `condition` for up to `timeout` seconds, then asserts it.
    @MainActor
    func wait(
        until condition: @autoclosure () -> Bool,
        _ what: String,
        timeout: TimeInterval = 3,
        file: StaticString = #filePath,
        line: UInt = #line
    ) async throws {
        let deadline = Date().addingTimeInterval(timeout)
        while !condition(), Date() < deadline { try await Task.sleep(for: .milliseconds(5)) }
        XCTAssertTrue(condition(), "timed out waiting for \(what)", file: file, line: line)
    }
}
