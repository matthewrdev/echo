import Foundation
import SwiftUI

@MainActor
final class ProcessingQueue: ObservableObject {
    private let client: ProjectClient
    private let store: ProcessingQueueStore
    private let processInfo: ProcessInfo
    private var worker: Task<Void, Never>?
    private var previousRunIDs: Set<String> = []
    @Published private(set) var jobs: [QueuedProcessingJob] = []
    @Published private(set) var running = false
    @Published private(set) var paused = true
    @Published private(set) var error: String?

    init(client: ProjectClient, store: ProcessingQueueStore, processInfo: ProcessInfo) {
        self.processInfo = processInfo
        self.client = client
        self.store = store
        do {
            jobs = try store.load().map { job in
                var job = job
                if job.status == "running" {
                    job.status = "interrupted"
                    job.message = "Echo closed during this job. Inspect its saved run before retrying."
                }
                return job
            }
        } catch { self.error = error.localizedDescription }
    }

    func enqueue(_ job: QueuedProcessingJob) {
        guard
            !jobs.contains(where: {
                $0.status == "pending" && $0.root == job.root && $0.artifactID == job.artifactID
                    && $0.target == job.target
            })
        else { return }
        var updated = jobs
        updated.append(job)
        persist(updated)
    }

    func remove(_ id: UUID) {
        guard jobs.first(where: { $0.id == id })?.status != "running" else { return }
        persist(jobs.filter { $0.id != id })
    }

    func retry(_ id: UUID) {
        guard let index = jobs.firstIndex(where: { $0.id == id }), jobs[index].status != "running" else { return }
        var updated = jobs
        updated[index].status = "pending"
        updated[index].message = ""
        persist(updated)
    }

    func start() {
        guard worker == nil, error == nil else { return }
        paused = false
        running = true
        let activity = processInfo.beginActivity(
            options: [.userInitiated, .idleSystemSleepDisabled], reason: "Processing queued reconstructions")
        worker = Task {
            defer {
                processInfo.endActivity(activity)
                running = false
                worker = nil
            }
            while !paused, let job = jobs.first(where: { $0.status == "pending" }) {
                await execute(job)
            }
        }
    }

    func pause() { paused = true }

    func stop() async throws {
        paused = true
        while running {
            if let job = jobs.first(where: { $0.status == "running" }) {
                let candidates = try await client.runs(root: job.root).filter {
                    $0.status == "running" && !previousRunIDs.contains($0.id)
                }
                guard candidates.count <= 1 else {
                    throw CLIError(
                        message: "Multiple new runs found. Stop the queued run from its project before quitting.")
                }
                if let run = candidates.first {
                    try await client.command(root: job.root, arguments: ["run", "cancel", run.id], progress: { _ in })
                }
            }
            try await Task.sleep(for: .milliseconds(300))
        }
    }

    private func execute(_ job: QueuedProcessingJob) async {
        do {
            let project = try await client.project(root: job.root)
            guard project.id == job.projectID, project.revision == job.revision else {
                throw CLIError(
                    message:
                        "Project inputs or settings changed after queueing. Remove this job and queue the updated project."
                )
            }
            let runs = try await client.runs(root: job.root)
            guard !runs.contains(where: { $0.status == "running" }) else {
                throw CLIError(message: "This project already has a running job. Retry after it finishes.")
            }
            previousRunIDs = Set(runs.map(\.id))
            guard !paused else { return }
            let settings = try store.settingsURL(for: job)
            guard update(job.id, status: "running", message: "Processing…") else {
                paused = true
                return
            }
            var arguments = [
                "run", "start", "--artifact", job.artifactID, "--target", job.target,
                "--settings", settings.path, "--outputs", "stages", "--events", "none",
            ]
            if job.settings.processingKind == .lod { arguments.append("--alpha-scene-graph") }
            try await client.command(root: job.root, arguments: arguments, progress: { _ in })
            let finished = try await client.runs(root: job.root).filter { !previousRunIDs.contains($0.id) }
            guard finished.count == 1, let run = finished.first else {
                throw CLIError(
                    message: "Could not uniquely identify the saved result. Inspect the project’s run history.")
            }
            if let index = jobs.firstIndex(where: { $0.id == job.id }) { jobs[index].runID = run.id }
            let completed = run.status == "completed"
            _ = update(
                job.id, status: completed ? "completed" : "interrupted",
                message: "Run \(run.id.prefix(8)): \(run.status)")
            if !completed { paused = true }
        } catch {
            _ = update(job.id, status: "failed", message: error.localizedDescription)
            paused = true
        }
    }

    @discardableResult
    private func update(_ id: UUID, status: String, message: String) -> Bool {
        guard let index = jobs.firstIndex(where: { $0.id == id }) else { return false }
        var updated = jobs
        updated[index].status = status
        updated[index].message = message
        return persist(updated)
    }

    @discardableResult
    private func persist(_ updated: [QueuedProcessingJob]) -> Bool {
        do {
            try store.save(updated)
            jobs = updated
            error = nil
            return true
        } catch {
            self.error = error.localizedDescription
            paused = true
            return false
        }
    }
}
