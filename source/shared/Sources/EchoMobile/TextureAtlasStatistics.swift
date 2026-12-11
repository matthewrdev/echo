import Foundation

public struct TextureAtlasStatistics {
    public let width: Int
    public let height: Int
    public let coveredTexels: Int
    public let paddingTexels: Int
    public let gutterPixels: Int?
    public let chartCount: Int?
    public let texelsPerWorldUnit: Double?
    public let reusedIslandCount: Int?
    public let sharedSwatchCount: Int?
    public let metricScale: Bool

    public var totalTexels: Int { width * height }
    public var emptyTexels: Int { totalTexels - coveredTexels - paddingTexels }
    public var coverage: Double { Double(coveredTexels) / Double(totalTexels) }
    public var padding: Double { Double(paddingTexels) / Double(totalTexels) }
    public var empty: Double { Double(emptyTexels) / Double(totalTexels) }
}
