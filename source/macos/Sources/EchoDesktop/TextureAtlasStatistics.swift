import Foundation

struct TextureAtlasStatistics {
    let size: Int
    let coveredTexels: Int
    let paddingTexels: Int
    let gutterPixels: Int
    let chartCount: Int?
    let texelsPerWorldUnit: Double?
    let reusedIslandCount: Int?
    let sharedSwatchCount: Int?
    let metricScale: Bool

    var totalTexels: Int { size * size }
    var emptyTexels: Int { totalTexels - coveredTexels - paddingTexels }
    var coverage: Double { Double(coveredTexels) / Double(totalTexels) }
    var padding: Double { Double(paddingTexels) / Double(totalTexels) }
    var empty: Double { Double(emptyTexels) / Double(totalTexels) }
}
