import Foundation

/// The mesh stage's dense-cloud labels: one record per occupied cell of a sparse grid.
struct CloudSemanticGrid {
    let cellSize: Double
    let keys: [Int64]
    let counts: [Int32]
    let vegetation: [Float]
    let rock: [Float]
    let multipleViews: [Bool]

    /// Cell centre in reconstruction coordinates; keys pack 21 bits per axis around ±2^20.
    func centre(_ index: Int) -> SIMD3<Float> {
        let offset: Int64 = 1 << 20
        let mask: Int64 = (1 << 21) - 1
        let key = keys[index]
        let x = Double(((key >> 42) & mask) - offset)
        let y = Double(((key >> 21) & mask) - offset)
        let z = Double((key & mask) - offset)
        return SIMD3(Float((x + 0.5) * cellSize), Float((y + 0.5) * cellSize), Float((z + 0.5) * cellSize))
    }

    /// Mirrors the engine's mesh lookup: vegetation needs four points, two views,
    /// 60% vegetation and at most 25% rock. Weaker evidence is shown as mixed.
    func label(_ index: Int) -> SemanticLabel {
        Self.classify(
            points: Int(counts[index]), vegetation: Double(vegetation[index]), rock: Double(rock[index]),
            multipleViews: multipleViews[index])
    }

    static func classify(points: Int, vegetation: Double, rock: Double, multipleViews: Bool) -> SemanticLabel {
        let accepted = points >= 4 && multipleViews && vegetation >= 0.6 && rock <= 0.25
        if accepted { return .vegetation }
        if rock >= 0.5 { return .rock }
        if vegetation >= 0.3 { return .mixed }
        return .unknown
    }
}
