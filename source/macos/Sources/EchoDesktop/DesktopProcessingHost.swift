import EchoJobs
import Foundation

@MainActor
final class DesktopProcessingHost {
    private let cli: CLIClient
    private let readJobs: () async throws -> [EchoHostJob]
    private(set) var jobs: [EchoHostJob] = []
    private var revision = 0

    init(cli: CLIClient, readJobs: @escaping () async throws -> [EchoHostJob]) {
        self.readJobs = readJobs
        self.cli = cli
    }

    func refresh() async throws {
        let requested = revision
        let latest = try await readJobs()
        guard requested == revision else { return }
        jobs = latest
        revision += 1
    }

    func submit(id: String, root: String, projectID: String, revision: Int, arguments: [String]) async throws {
        var command = ["jobs", "submit", "--job-id", id, "--project", ProjectFileLocation.canonical(root)]
        if !arguments.contains("--run") {
            command += ["--project-id", projectID, "--revision", String(revision)]
        }
        command += arguments
        let data = try await cli.execute(command) { _ in }
        let job = try JSONDecoder().decode(EchoHostJob.self, from: data)
        guard job.id == id else { throw CLIError(message: "Echo Host returned an unexpected job ID.") }
        self.revision += 1
        jobs.removeAll { $0.id == id }
        jobs.append(job)
    }

    func control(_ action: String, id: String) async throws {
        _ = try await cli.execute(["jobs", action, id]) { _ in }
        try await refresh()
    }

    func active(root: String, run: String?) -> EchoHostJob? {
        guard !root.isEmpty else { return nil }
        let path = URL(fileURLWithPath: root).resolvingSymlinksInPath().path
        let matches = jobs.filter {
            ["queued", "running", "paused", "cancelling"].contains($0.state)
                && ProjectFileLocation.root(URL(fileURLWithPath: $0.project)).resolvingSymlinksInPath().path == path
        }
        if let run {
            return matches.first { $0.runId == run }
                ?? matches.first { $0.runId == nil && $0.state != "queued" }
        }
        return matches.first { $0.state != "queued" } ?? matches.first
    }
}
