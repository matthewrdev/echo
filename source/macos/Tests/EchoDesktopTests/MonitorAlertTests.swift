import EchoJobs
import XCTest

final class MonitorAlertTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 1000)

    private func job(_ state: String, id: String = "1", progress: Double = 0) throws -> EchoHostJob {
        let started = state == "queued" ? "null" : "\"2026-12-19T07:21:50Z\""
        let json = """
            {"id":"\(id)","state":"\(state)","submittedAt":"2026-12-19T07:00:00Z","project":"/tmp/Test.echo","startedAt":\(started),"progress":\(progress)}
            """
        return try JSONDecoder().decode(EchoHostJob.self, from: Data(json.utf8))
    }

    func testStartPauseResumeAndCompletionWithoutDuplicateAlerts() throws {
        var tracker = MonitorAlertTracker()
        XCTAssertTrue(tracker.update([try job("queued")], now: now).isEmpty)
        XCTAssertEqual(tracker.update([try job("running")], now: now).map(\.kind), [.started])
        XCTAssertTrue(tracker.update([try job("paused")], now: now).isEmpty)
        XCTAssertTrue(tracker.update([try job("running")], now: now).isEmpty)
        let finished = try job("completed")
        XCTAssertEqual(tracker.update([finished], now: now).map(\.kind), [.completed, .queueCompleted])
        XCTAssertTrue(tracker.update([finished], now: now).isEmpty)
    }

    func testHistoricalJobsAndFastFailureBetweenPolls() throws {
        var tracker = MonitorAlertTracker()
        let history = try job("completed")
        XCTAssertTrue(tracker.update([history], now: now).isEmpty)
        let failure = try job("failed", id: "2")
        let queued = try job("queued", id: "3")
        XCTAssertEqual(tracker.update([history, failure, queued], now: now).map(\.kind), [.started, .failed])
    }

    func testStallOncePerPeriodWithProgressAndPauseReset() throws {
        var tracker = MonitorAlertTracker()
        let running = try job("running")
        XCTAssertTrue(tracker.update([running], now: now).isEmpty)
        XCTAssertTrue(tracker.update([running], now: now + 599).isEmpty)
        XCTAssertEqual(tracker.update([running], now: now + 600).map(\.kind), [.stalled])
        XCTAssertTrue(tracker.update([running], now: now + 900).isEmpty)
        let progress = try job("running", progress: 0.2)
        XCTAssertTrue(tracker.update([progress], now: now + 901).isEmpty)
        XCTAssertEqual(tracker.update([progress], now: now + 1501).map(\.kind), [.stalled])
        XCTAssertTrue(tracker.update([try job("paused")], now: now + 2500).isEmpty)
        XCTAssertTrue(tracker.update([progress], now: now + 3500).isEmpty)
    }

    func testDiskAndDisconnectAlertOnceUntilRecovery() {
        var tracker = MonitorAlertTracker()
        XCTAssertTrue(tracker.connection(running: false, hasWork: false).isEmpty)
        XCTAssertTrue(tracker.connection(running: true, hasWork: true).isEmpty)
        XCTAssertEqual(tracker.connection(running: false, hasWork: true).map(\.kind), [.disconnected])
        XCTAssertTrue(tracker.connection(running: false, hasWork: true).isEmpty)
        XCTAssertTrue(tracker.connection(running: true, hasWork: false).isEmpty)
        XCTAssertTrue(tracker.connection(running: false, hasWork: false, intentionalStop: true).isEmpty)
        XCTAssertEqual(tracker.diskSpace(["disk": 99]).map(\.kind), [.lowDisk])
        XCTAssertTrue(tracker.diskSpace(["disk": 90]).isEmpty)
        XCTAssertTrue(tracker.diskSpace(["disk": 10_000_000_000]).isEmpty)
        XCTAssertEqual(tracker.diskSpace(["disk": 98]).map(\.kind), [.lowDisk])
    }
}
