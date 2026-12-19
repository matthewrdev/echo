import EchoMobile
import Foundation

final class CLIProjectClient: ProjectClient {
    private let cli: CLIClient
    private let traces: any PerformanceTraceReading

    init(cli: CLIClient, traces: any PerformanceTraceReading = PackedTraceReader()) {
        self.cli = cli
        self.traces = traces
    }

    func pollFiles(root: String, selectedRun: String?, activeRun: String?) async -> WorkspacePollFiles? {
        await Task.detached(priority: .utility) {
            WorkspacePollFiles.read(root: root, selectedRun: selectedRun, activeRun: activeRun)
        }.value
    }

    func objectMask(root: String, run: String, photo: String) async throws -> ObjectMaskResult {
        let data = try await cli.execute(
            ["--project", root, "preflight", "objects", "--run", run, "--image-id", photo], progress: { _ in })
        return try JSONDecoder().decode(ObjectMaskResult.self, from: data)
    }

    func regionPreview(root: String, artifact: String) async throws -> RegionPreview {
        let bytes = try await cli.execute(
            ["--project", root, "artifact-preview", "--artifact", artifact], progress: { _ in })
        return try JSONDecoder().decode(RegionPreview.self, from: bytes)
    }

    func regionTerrain(root: String, artifact: String, source: String) async throws -> CaptureTerrain {
        let bytes = try await cli.execute(
            ["--project", root, "artifact-preview", "--artifact", artifact, "--source", source], progress: { _ in })
        let grid = try JSONDecoder().decode(CaptureTerrain.self, from: bytes)
        try grid.validate()
        return grid
    }

    func project(root: String) async throws -> ProjectData {
        let bytes = try await cli.execute(["--project", root, "project", "info"], progress: { _ in })
        return try JSONDecoder().decode(ProjectData.self, from: bytes)
    }

    func depthRange(root: String, run: String, settings: ProcessingSettings) async throws -> DepthRangePreview {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("echo-depth-range-\(UUID()).json")
        try JSONEncoder().encode(settings).write(to: file, options: .atomic)
        defer { try? FileManager.default.removeItem(at: file) }
        let bytes = try await cli.execute(
            ["--project", root, "depth-range", "--run", run, "--settings", file.path], progress: { _ in })
        return try JSONDecoder().decode(DepthRangePreview.self, from: bytes)
    }

    func photoTrimming(root: String, options: PhotoTrimmingOptions, applyRevision: Int?) async throws
        -> PhotoTrimmingResponse
    {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("echo-photo-trimming-\(UUID()).json")
        try JSONEncoder().encode(options).write(to: file, options: .atomic)
        defer { try? FileManager.default.removeItem(at: file) }
        var arguments = ["--project", root, "images", "deduplicate", "--settings", file.path]
        if let applyRevision { arguments += ["--apply", "--revision", String(applyRevision)] }
        let bytes = try await cli.execute(arguments, progress: { _ in })
        return try JSONDecoder().decode(PhotoTrimmingResponse.self, from: bytes)
    }

    func measureVolume(root: String, run: String, surface: MeshMeasurementSurface = .model) async throws
        -> MeshMeasurementResult
    {
        let bytes = try await cli.execute(
            ["--project", root, "measure", "volume", "--run", run, "--surface", surface.commandValue],
            progress: { _ in })
        return try JSONDecoder().decode(MeshMeasurementResult.self, from: bytes)
    }

    func rename(root: String, name: String, renameFolder: Bool) async throws -> ProjectRenameResult {
        var arguments = ["--project", root, "project", "rename", "--name", name]
        if renameFolder { arguments.append("--rename-folder") }
        let bytes = try await cli.execute(arguments, progress: { _ in })
        return try JSONDecoder().decode(ProjectRenameResult.self, from: bytes)
    }

    func clone(root: String, name: String, artifacts: [String]) async throws -> ProjectCloneResult {
        var arguments = ["--project", root, "project", "clone", "--name", name]
        if !artifacts.isEmpty { arguments += ["--artifacts", artifacts.joined(separator: ",")] }
        let bytes = try await cli.execute(arguments, progress: { _ in })
        return try JSONDecoder().decode(ProjectCloneResult.self, from: bytes)
    }

    func stitchTerrain(_ request: TerrainStitchRequest, output: URL) async throws {
        let manifest = FileManager.default.temporaryDirectory.appendingPathComponent("echo-terrain-\(UUID()).json")
        try JSONEncoder().encode(request).write(to: manifest, options: .atomic)
        defer { try? FileManager.default.removeItem(at: manifest) }
        _ = try await cli.execute(["stitch-terrain", manifest.path, "--output", output.path], progress: { _ in })
    }

    func storage(root: String) async throws -> ArtifactStorageInventory {
        let bytes = try await cli.execute(["--project", root, "storage", "list"], progress: { _ in })
        return try JSONDecoder().decode(ArtifactStorageInventory.self, from: bytes)
    }

    func deletionPlan(root: String, selection: ArtifactDeletionSelection) async throws -> ArtifactDeletionPlan {
        let arguments = ["--project", root, "storage", "plan"] + selection.arguments
        let bytes = try await cli.execute(arguments, progress: { _ in })
        return try JSONDecoder().decode(ArtifactDeletionPlan.self, from: bytes)
    }

    func qualityReport(root: String, run: String) async throws -> DesktopReview {
        let bytes = try await cli.executeUnlogged(["--project", root, "quality-report", "--run", run])
        let report = try JSONDecoder().decode(DesktopReview.self, from: bytes)
        try report.validate()
        return report
    }

    func inspect(root: String, run: String) async throws -> Inspection {
        try await inspect(root: root, run: run, cached: nil)
    }

    func inspect(root: String, run: String, cached: Inspection?) async throws -> Inspection {
        let summary = ["--project", root, "inspect", "--run", run, "--summary"]
        var arguments = summary
        let token = cached.map { "\($0.project.id):\($0.project.revision)" } ?? "none"
        arguments += ["--known-project", token]
        if let snapshotToken = cached?.run?.snapshotToken {
            arguments += ["--known-snapshot", snapshotToken]
        }
        let bytes: Data
        do {
            bytes = try await cli.executeUnlogged(arguments)
        } catch let error as CLIError where error.message.hasPrefix("Unknown option: --known-") {
            bytes = try await cli.executeUnlogged(summary)
        }
        return try JSONDecoder().decode(WorkspaceInspectionResponse.self, from: bytes).inspection(cached: cached)
    }

    func run(root: String, id: String) async throws -> RunData {
        let bytes = try await cli.executeUnlogged(["--project", root, "run", "status", id])
        return try JSONDecoder().decode(RunData.self, from: bytes)
    }

    func metadata(root: String, imageID: String) async throws -> [String: JSONValue] {
        let bytes = try await cli.execute(["--project", root, "images", "metadata", imageID], progress: { _ in })
        return try JSONDecoder().decode([String: JSONValue].self, from: bytes)
    }

    func metadataPayload(root: String, imageID: String, tag: String) async throws -> Data {
        let bytes = try await cli.execute(["--project", root, "images", "payload", imageID, tag], progress: { _ in })
        return try JSONDecoder().decode(Data.self, from: bytes)
    }

    func performanceTraces(root: String) async throws -> [PerformanceTraceSummary] {
        try await traces.list(root: root)
    }

    func performanceTrace(root: String, run: String, attempt: String) async throws -> PerformanceTraceDocument {
        try await traces.document(root: root, run: run, attempt: attempt)
    }

    func runs(root: String) async throws -> [RunSummary] {
        let bytes = try await cli.executeUnlogged(["--project", root, "run", "list"])
        return try JSONDecoder().decode([RunSummary].self, from: bytes)
    }

    func command(root: String?, arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws {
        let prefix = root.map { ["--project", $0] } ?? []
        _ = try await cli.execute(prefix + arguments, progress: progress)
    }

    func importValue<T: Encodable>(root: String, command: String, value: T) async throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("echo-input-\(UUID().uuidString).json")
        try JSONEncoder().encode(value).write(to: file, options: .atomic)
        defer { try? FileManager.default.removeItem(at: file) }
        try await self.command(root: root, arguments: [command, "import", file.path], progress: { _ in })
    }
}
