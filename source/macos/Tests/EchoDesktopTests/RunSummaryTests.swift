import XCTest

@testable import EchoDesktop

final class RunSummaryTests: XCTestCase {
    func testHistoryShowsLocalDateAndTimeForEquivalentInstants() throws {
        let instant = try Date.ISO8601FormatStyle().parse("2026-12-06T03:00:15Z")
        let expected = instant.formatted(date: .long, time: .shortened)
        for timestamp in ["2026-12-06T03:00:15.524295+00:00", "2026-12-06T14:00:15+11:00"] {
            let run = RunSummary(id: "6709f1f5", status: "completed", target: "texture", created: timestamp)
            XCTAssertEqual(run.displayDate, expected)
        }
    }

    func testUnrecognisedTimestampRemainsVisible() {
        let run = RunSummary(id: "test", status: "completed", target: "texture", created: "unknown")
        XCTAssertEqual(run.displayDate, "unknown")
    }
}
