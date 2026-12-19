import XCTest

@testable import EchoDesktop

final class ProcessingQueueTests: XCTestCase {
    @MainActor
    func testPersistsSequentialJobsAndRejectsChangedProject() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FileProcessingQueueStore(root: root, files: .default)
        let cli = TestHostCLI()
        let queue = ProcessingQueue(
            client: CLIProjectClient(cli: cli), store: store, processInfo: .processInfo,
            host: DesktopProcessingHost(cli: cli, readJobs: cli.readJobs))
        for target in ["alignment", "export"] {
            queue.enqueue(
                QueuedProcessingJob(
                    root: "/project", projectID: "p", projectName: "Project",
                    revision: 1, artifactID: "default", target: target, settings: ProcessingSettings()))
        }
        queue.start()
        for _ in 0..<100 where queue.running { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertFalse(queue.running)
        XCTAssertEqual(cli.submissions.count, 2)
        XCTAssertEqual(queue.jobs.compactMap(\.hostID), cli.submissions.map { $0[3] })
        queue.pause()
        XCTAssertTrue(queue.jobs.allSatisfy { $0.status == "queued" })
        XCTAssertEqual(try store.load().count, 2)
        queue.enqueue(
            QueuedProcessingJob(
                root: "/changed", projectID: "p", projectName: "Changed",
                revision: 0, artifactID: "default", target: "export", settings: ProcessingSettings()))
        queue.start()
        for _ in 0..<100 where queue.running { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(cli.submissions.count, 2)
        XCTAssertEqual(queue.jobs.last?.status, "failed")
        XCTAssertTrue(queue.paused)
    }

    @MainActor
    func testMissingHostJobIsInterruptedWithoutResubmission() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FileProcessingQueueStore(root: root, files: .default)
        var job = QueuedProcessingJob(
            root: "/project", projectID: "p", projectName: "Project",
            revision: 1, artifactID: "default", target: "export", settings: ProcessingSettings())
        job.status = "running"
        job.hostID = UUID().uuidString
        try store.save([job])
        let cli = TestHostCLI()
        let queue = ProcessingQueue(
            client: CLIProjectClient(cli: cli), store: store, processInfo: .processInfo,
            host: DesktopProcessingHost(cli: cli, readJobs: cli.readJobs))
        await queue.refreshHost()
        XCTAssertTrue(cli.submissions.isEmpty)
        XCTAssertFalse(queue.running)
        XCTAssertTrue(queue.paused)
        XCTAssertEqual(queue.jobs.first?.status, "interrupted")
    }
}
