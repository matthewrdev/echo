import XCTest

@testable import EchoDesktop

final class DroneImportMonitorTests: XCTestCase {
    func testLatestValidProgressIncludesSkippedFilesAndResetsForRefresh() {
        let monitor = DroneImportMonitor()
        monitor.receive(
            #"{"type":"imageImportSkipped","completed":3,"count":2,"skipped":1,"total":4,"name":"DJI.jpg"}"#,
            stage: "Importing")
        monitor.receive("{}", stage: "Ignore")
        monitor.receive(#"{"type":"imageImported","completed":5,"count":5,"skipped":0,"total":4}"#, stage: "Ignore")
        XCTAssertEqual(monitor.snapshot.fraction, 0.75)
        XCTAssertEqual(monitor.snapshot.stage, "Importing")
        XCTAssertTrue(monitor.snapshot.detail.contains("DJI.jpg"))
        XCTAssertTrue(monitor.snapshot.detail.contains("1 already present"))
        monitor.update("Refreshing")
        XCTAssertNil(monitor.snapshot.fraction)
        XCTAssertTrue(monitor.snapshot.detail.isEmpty)
    }
}
