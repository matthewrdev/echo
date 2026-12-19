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

extension ProjectClient {
    func objectMask(root: String, run: String, photo: String) async throws -> ObjectMaskResult {
        throw CocoaError(.featureUnsupported)
    }

    func regionPreview(root: String, artifact: String) async throws -> RegionPreview {
        throw CocoaError(.featureUnsupported)
    }

    func regionTerrain(root: String, artifact: String, source: String) async throws -> CaptureTerrain {
        throw CocoaError(.featureUnsupported)
    }

    func qualityReport(root: String, run: String) async throws -> DesktopReview {
        throw CocoaError(.featureUnsupported)
    }

    func depthRange(root: String, run: String, settings: ProcessingSettings) async throws -> DepthRangePreview {
        throw CocoaError(.featureUnsupported)
    }

    func photoTrimming(root: String, options: PhotoTrimmingOptions, applyRevision: Int?) async throws
        -> PhotoTrimmingResponse
    {
        throw CocoaError(.featureUnsupported)
    }

    func measureVolume(root: String, run: String, surface: MeshMeasurementSurface = .model) async throws
        -> MeshMeasurementResult
    {
        throw CocoaError(.featureUnsupported)
    }

    func inspect(root: String, run: String, cached: Inspection?) async throws -> Inspection {
        try await inspect(root: root, run: run)
    }

    func pollFiles(root: String, selectedRun: String?, activeRun: String?) async -> WorkspacePollFiles? {
        nil
    }
}
