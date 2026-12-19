import EchoMobile
import Foundation

protocol ProjectClient {
    func objectMask(root: String, run: String, photo: String) async throws -> ObjectMaskResult
    func regionPreview(root: String, artifact: String) async throws -> RegionPreview
    func regionTerrain(root: String, artifact: String, source: String) async throws -> CaptureTerrain
    func qualityReport(root: String, run: String) async throws -> DesktopReview
    func depthRange(root: String, run: String, settings: ProcessingSettings) async throws -> DepthRangePreview
    func photoTrimming(root: String, options: PhotoTrimmingOptions, applyRevision: Int?) async throws
        -> PhotoTrimmingResponse
    func measureVolume(root: String, run: String, surface: MeshMeasurementSurface) async throws -> MeshMeasurementResult
    func pollFiles(root: String, selectedRun: String?, activeRun: String?) async -> WorkspacePollFiles?
    func project(root: String) async throws -> ProjectData
    func rename(root: String, name: String, renameFolder: Bool) async throws -> ProjectRenameResult
    func clone(root: String, name: String, artifacts: [String]) async throws -> ProjectCloneResult
    func stitchTerrain(_ request: TerrainStitchRequest, output: URL) async throws
    func storage(root: String) async throws -> ArtifactStorageInventory
    func deletionPlan(root: String, selection: ArtifactDeletionSelection) async throws -> ArtifactDeletionPlan
    func inspect(root: String, run: String) async throws -> Inspection
    func inspect(root: String, run: String, cached: Inspection?) async throws -> Inspection
    func run(root: String, id: String) async throws -> RunData
    func metadata(root: String, imageID: String) async throws -> [String: JSONValue]
    func metadataPayload(root: String, imageID: String, tag: String) async throws -> Data
    func performanceTraces(root: String) async throws -> [PerformanceTraceSummary]
    func performanceTrace(root: String, run: String, attempt: String) async throws -> PerformanceTraceDocument
    func runs(root: String) async throws -> [RunSummary]
    func command(root: String?, arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws
    func importValue<T: Encodable>(root: String, command: String, value: T) async throws
}
