import XCTest

@testable import EchoMobile

final class ProcessingNotificationTests: XCTestCase {
    func testOnlyMatchingFinishedJobAnnouncesSuccess() {
        let running = DesktopProcessingStatus(
            projectId: "p", jobId: "j", state: "running", stage: "", message: "", runId: nil)
        let done = DesktopProcessingStatus(
            projectId: "p", jobId: "j", state: "completed", stage: "", message: "", runId: nil)
        XCTAssertNil(running.notificationTitle(for: "j", project: "p"))
        let success = done.notificationTitle(for: "j", project: "p")
        XCTAssertNotNil(success)
        XCTAssertNotEqual(done.notificationTitle(for: "x", project: "p"), success)
        XCTAssertNotEqual(done.notificationTitle(for: "j", project: "x"), success)
    }
}
