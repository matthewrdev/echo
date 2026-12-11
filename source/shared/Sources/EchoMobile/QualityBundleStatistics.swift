import Foundation

public struct QualityBundleStatistics: Codable, Sendable {
    public let tracks: Int
    public let observations: Int
    public let acceptedIterations: Int
    public let initialMedianError: Double
    public let finalMedianError: Double
    public let errorUnit: String
}
