import Foundation

public struct MobileDepthSummary: Codable, Sendable {
    public let width: Int
    public let height: Int
    public let supportedSamples: Int
    public let totalSamples: Int
    public let near: Double
    public let far: Double
}
