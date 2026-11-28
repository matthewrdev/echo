import Foundation

public struct DesktopReview: Codable, Sendable {
    public let createdUtc: String?
    public let processingSettings: PhoneProcessingSettings?
    public let version: Int
    public let projectId: String
    public let projectName: String
    public let runId: String
    public let frame: String
    public let georeferenced: Bool
    public let cameras: [DesktopCamera]
    public let points: [[Double]]
    public let photos: [DesktopPhoto]
    public let modelBytes: Int
    public let modelSha256: String?
    public let warnings: [String]?
    public let triangleCount: Int?
    public let completedStages: [String]?
    public var gpuOperations: [String]?
    public var gpuDevices: [String]?
    public var algorithmVersion: Int?
    public var reuse: PhoneProcessingReuse?
    public var gpuMilliseconds: Double?
    public var depthExecutions: [PhoneDepthExecution]?

    public func validate() throws {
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
