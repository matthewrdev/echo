import XCTest

@testable import EchoDesktop

final class DesktopProcessingHostTests: XCTestCase {
    @MainActor
    func testBackToProjectsLeavesRunningJobAvailableAndProtectsLocalWork() async throws {
        let folder = URL.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let cli = TestHostCLI()
        cli.states = ["job": "running"]
        let client = CLIProjectClient(cli: TestSavedArtifactCLIClient())
        let queue = ProcessingQueue(
            client: client, store: FileProcessingQueueStore(root: folder, files: .default),
            processInfo: .processInfo, host: DesktopProcessingHost(cli: cli, readJobs: cli.readJobs))
        let workspace = WorkspaceViewModel(
            client: client, project: "/project", logReader: RunLogReader(formatter: RunEventFormatter()),
            eventFormatter: RunEventFormatter(), recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults),
            clipboard: SystemTextClipboard(), processingQueue: queue)
        await queue.refreshHost()
        await workspace.reload()
        XCTAssertEqual(workspace.hostJob?.id, "job")
        XCTAssertNotNil(workspace.activeRun)
        XCTAssertFalse(workspace.canEdit)
        workspace.busy = true
        workspace.showProjects()
        XCTAssertNotNil(workspace.inspection)

        workspace.busy = false
        XCTAssertTrue(workspace.canSwitchProjects)
        workspace.showProjects()
        XCTAssertNil(workspace.inspection)
        XCTAssertNil(workspace.hostJob)
        XCTAssertTrue(workspace.root.isEmpty)
        XCTAssertEqual(queue.activeJobs.map(\.id), ["job"])
        workspace.openRecent(RecentProject(path: "/project", name: "Project", lastOpened: Date()))
        for _ in 0..<100 where workspace.openingProject { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(workspace.hostJob?.id, "job")
        XCTAssertFalse(workspace.canEdit)
        XCTAssertEqual(cli.states["job"], "running")
        XCTAssertTrue(cli.submissions.isEmpty)
    }

    @MainActor
    func testHomeIncludesJobsSubmittedOutsideDesktopAndDropsFinishedJobs() async {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let cli = TestHostCLI()
        cli.states = ["phone": "running", "cli": "paused", "later": "queued", "old": "completed"]
        let queue = ProcessingQueue(
            client: CLIProjectClient(cli: cli),
            store: FileProcessingQueueStore(root: root, files: .default), processInfo: .processInfo,
            host: DesktopProcessingHost(cli: cli, readJobs: cli.readJobs))
        await queue.refreshHost()
        XCTAssertTrue(queue.jobs.isEmpty)
        XCTAssertEqual(Set(queue.activeJobs.map(\.id)), ["phone", "cli", "later"])
        cli.states = ["phone": "completed", "cli": "cancelled", "later": "failed"]
        await queue.refreshHost()
        XCTAssertTrue(queue.activeJobs.isEmpty)
    }

    @MainActor
    func testResumeUsesSavedInputsAndDoesNotSendStartOnlyFlags() async throws {
        let cli = TestHostCLI()
        let host = DesktopProcessingHost(cli: cli, readJobs: cli.readJobs)
        try await host.submit(
            id: UUID().uuidString, root: "/project", projectID: "p", revision: 3, arguments: ["--run", "saved"])
        let command = try XCTUnwrap(cli.submissions.first)
        XCTAssertFalse(command.contains("--revision"))
        XCTAssertFalse(command.contains("--project-id"))
        XCTAssertTrue(command.contains("--run"))
    }

    @MainActor
    func testSubmissionAndRelaunchAttachToExistingJobWithoutResubmitting() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FileProcessingQueueStore(root: root, files: .default)
        let cli = TestHostCLI()
        let client = CLIProjectClient(cli: cli)
        let host = DesktopProcessingHost(cli: cli, readJobs: cli.readJobs)
        let queue = ProcessingQueue(client: client, store: store, processInfo: .processInfo, host: host)
        for target in ["alignment", "export"] {
            queue.enqueue(
                QueuedProcessingJob(
                    root: "/project", projectID: "p", projectName: "Project", revision: 1,
                    artifactID: "default", target: target, settings: ProcessingSettings()))
        }
        queue.start()
        for _ in 0..<100 where queue.running { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(queue.jobs.map(\.status), ["queued", "queued"])
        XCTAssertTrue(cli.submissions.allSatisfy { $0.contains("--revision") && !$0.contains("--follow") })
        let first = try XCTUnwrap(queue.jobs.first?.hostID)
        cli.states[first] = "running"
        let reopenedHost = DesktopProcessingHost(cli: cli, readJobs: cli.readJobs)
        let reopened = ProcessingQueue(client: client, store: store, processInfo: .processInfo, host: reopenedHost)
        await reopened.refreshHost()
        XCTAssertEqual(reopenedHost.active(root: "/project", run: nil)?.id, first)
        XCTAssertNil(reopenedHost.active(root: "/unrelated", run: nil))
        XCTAssertEqual(reopened.jobs.map(\.status), ["running", "queued"])
        try await reopened.control("cancel", id: first)
        XCTAssertEqual(reopened.jobs.map(\.status), ["cancelled", "queued"])
        XCTAssertEqual(cli.submissions.count, 2)
    }
}
