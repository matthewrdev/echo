import XCTest

@testable import EchoDesktop

final class ProcessingQueueTests: XCTestCase {
    @MainActor
    func testPersistsSequentialJobsAndRejectsChangedProject() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FileProcessingQueueStore(root: root, files: .default)
        let cli = TestProcessingQueueCLIClient()
        let queue = ProcessingQueue(client: CLIProjectClient(cli: cli), store: store, processInfo: .processInfo)
        for target in ["alignment", "export"] {
            queue.enqueue(
                QueuedProcessingJob(
                    root: "/project", projectID: "p", projectName: "Project",
                    revision: 1, artifactID: "default", target: target, settings: ProcessingSettings()))
        }
        queue.start()
        for _ in 0..<100 where queue.running { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertFalse(queue.running)
        XCTAssertEqual(cli.starts.count, 2)
        XCTAssertTrue(queue.jobs.allSatisfy { $0.status == "completed" && $0.runID != nil })
        XCTAssertEqual(try store.load().count, 2)
        queue.enqueue(
            QueuedProcessingJob(
                root: "/changed", projectID: "p", projectName: "Changed",
                revision: 0, artifactID: "default", target: "export", settings: ProcessingSettings()))
        queue.start()
        for _ in 0..<100 where queue.running { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(cli.starts.count, 2)
        XCTAssertEqual(queue.jobs.last?.status, "failed")
        XCTAssertTrue(queue.paused)
    }

    @MainActor
    func testStopCancelsCurrentRunAndLeavesLaterJobsPending() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let cli = TestProcessingQueueCLIClient()
        cli.waitsForCancellation = true
        let queue = ProcessingQueue(
            client: CLIProjectClient(cli: cli),
            store: FileProcessingQueueStore(root: root, files: .default), processInfo: .processInfo)
        for target in ["alignment", "export"] {
            queue.enqueue(
                QueuedProcessingJob(
                    root: "/project", projectID: "p", projectName: "Project",
                    revision: 1, artifactID: "default", target: target, settings: ProcessingSettings()))
        }
        queue.start()
        for _ in 0..<100 where cli.activeRunID == nil { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertNotNil(cli.activeRunID)
        try await queue.stop()
        XCTAssertFalse(queue.running)
        XCTAssertTrue(cli.cancelled)
        XCTAssertEqual(cli.starts.count, 1)
        XCTAssertEqual(queue.jobs.map(\.status), ["interrupted", "pending"])
    }

    @MainActor
    func testReopenNeverAutomaticallyRestartsInterruptedJob() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FileProcessingQueueStore(root: root, files: .default)
        var job = QueuedProcessingJob(
            root: "/project", projectID: "p", projectName: "Project",
            revision: 1, artifactID: "default", target: "export", settings: ProcessingSettings())
        job.status = "running"
        try store.save([job])
        let queue = ProcessingQueue(
            client: CLIProjectClient(cli: TestProcessingQueueCLIClient()), store: store, processInfo: .processInfo)
        XCTAssertFalse(queue.running)
        XCTAssertTrue(queue.paused)
        XCTAssertEqual(queue.jobs.first?.status, "interrupted")
    }
}
