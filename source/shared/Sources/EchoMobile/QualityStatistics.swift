import Foundation

public struct QualityStatistics: Codable, Sendable {
    public let processingSeconds: Double?
    public let stageSeconds: [String: Double]?
    public let version: Int
    public let sparsePoints: Int
    public let evaluatedObservations: Int
    public let medianReprojectionError: Double?
    public let p95ReprojectionError: Double?
    public let errorUnit: String
    public let errorHistogram: [Int]
    public let connectedComponents: Int
    public let connectionCount: Int
    public let connections: [QualityConnection]
    public let photos: [QualityPhotoStatistics]
    public let bundle: QualityBundleStatistics?
    public let survey: QualitySurveyStatistics?
    public let captureStart: String?
    public let captureEnd: String?
    public let settingsJson: String?
}
