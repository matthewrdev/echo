import XCTest

@testable import EchoMobile

final class ProcessingNotificationTests: XCTestCase {
    func testOnlyMatchingFinishedJobAnnouncesSuccess() {
        let done = DesktopProcessingStatus(
            projectId: "p", jobId: "j", state: "completed", stage: "", message: "", runId: nil)
        for state in ["queued", "running", "paused", "cancelling"] {
            let active = DesktopProcessingStatus(
                projectId: "p", jobId: "j", state: state, stage: "", message: "", runId: nil)
            XCTAssertNil(active.notificationTitle(for: "j", project: "p"))
        }
        let success = done.notificationTitle(for: "j", project: "p")
        XCTAssertNotNil(success)
        XCTAssertNotEqual(done.notificationTitle(for: "x", project: "p"), success)
        XCTAssertNotEqual(done.notificationTitle(for: "j", project: "x"), success)
    }
}
