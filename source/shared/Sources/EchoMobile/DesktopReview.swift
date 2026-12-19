import Foundation

public struct DesktopReview: Codable, Sendable {
    public var createdUtc: String?
    public var status: String? = nil
    public var quality: QualityStatistics? = nil
    public let processingSettings: PhoneProcessingSettings?
    public let version: Int
    public let projectId: String
    public let projectName: String
    public var runId: String
    public var origin: MobileGeographicOrigin?
    public let frame: String
    public let georeferenced: Bool
    public let cameras: [DesktopCamera]
    public var points: [[Double]]
    public var pointConfidence: [Double?]? = nil
    public var pointPhotos: [[String]]? = nil
    public let photos: [DesktopPhoto]
    public var modelBytes: Int
    public var modelSha256: String?
    public var warnings: [String]?
    public var triangleCount: Int?
    public var completedStages: [String]?
    public var gpuOperations: [String]?
    public var gpuDevices: [String]?
    public var algorithmVersion: Int?
    public var reuse: PhoneProcessingReuse?
    public var gpuMilliseconds: Double?
    public var depthExecutions: [PhoneDepthExecution]?

    func validatePreview(project: String, run: String) throws {
        try validate()
        guard projectId == project, runId == run, status == "running",
            points.count <= 4096, cameras.isEmpty, photos.isEmpty, modelBytes == 0, modelSha256 == nil,
            let stages = completedStages, stages.count <= 1, points.isEmpty == stages.isEmpty,
            stages.allSatisfy({ ["alignment", "cloud", "mesh"].contains($0) })
        else {
            throw MobileError("Preview does not match this active run.")
        }
    }

    public func validate() throws {
        if let quality {
            let metrics = [quality.medianReprojectionError, quality.p95ReprojectionError].compactMap { $0 }
            guard quality.version == 1, quality.photos.count <= 100000, quality.connections.count <= 10000,
                quality.errorHistogram.count == 9, quality.errorHistogram.allSatisfy({ $0 >= 0 }),
                metrics.allSatisfy({ $0.isFinite && $0 >= 0 })
            else { throw MobileError("Invalid quality report statistics.") }
        }
        if let origin {
            guard origin.latitude.isFinite, abs(origin.latitude) <= 85,
                origin.longitude.isFinite, abs(origin.longitude) <= 180,
                origin.altitude?.isFinite != false,
                origin.uncertaintyMetres.isFinite, origin.uncertaintyMetres > 0
            else { throw MobileError("Invalid geographic origin.") }
        }
        if let pointConfidence {
            guard pointConfidence.count == points.count,
                pointConfidence.allSatisfy({ $0 == nil || $0!.isFinite && $0! >= 0 && $0! <= 1 })
            else { throw MobileError("Invalid saved point confidence.") }
        }
        if let pointPhotos {
            let cameraIDs = Set(cameras.map(\.id))
            guard pointPhotos.count == points.count,
                pointPhotos.allSatisfy({
                    $0.count <= cameras.count && Set($0).count == $0.count && $0.allSatisfy(cameraIDs.contains)
                })
            else { throw MobileError("Invalid photo support in this result.") }
        }
        let validCounts = cameras.count <= 2000 && photos.count <= 5000 && points.count <= 20000
        let validPoints = points.allSatisfy { $0.count == 3 && $0.allSatisfy { $0.isFinite && abs($0) < 1e10 } }
        let validCameras = cameras.allSatisfy {
            $0.centre.count == 3 && $0.rotation.count == 9
                && ($0.centre + $0.rotation).allSatisfy { $0.isFinite && abs($0) < 1e10 }
        }
        guard version == 1, validCounts, validPoints, validCameras,
            Set(cameras.map(\.id)).count == cameras.count, Set(photos.map(\.id)).count == photos.count,
            modelBytes >= 0
        else { throw MobileError("This desktop review is invalid or too large for mobile.") }
    }
}
