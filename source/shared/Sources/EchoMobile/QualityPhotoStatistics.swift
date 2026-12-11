import Foundation

public struct QualityPhotoStatistics: Codable, Identifiable, Sendable {
    public let id: String
    public let name: String
    public let camera: String
    public let width: Int
    public let height: Int
    public let registered: Bool
    public let detectedFeatures: Int?
    public let observations: Int
    public let medianError: Double?
    public let p95Error: Double?
    public let initialFocalPixels: Double?
    public let refinedFocalPixels: Double?
    public let calibrationSource: String
}
