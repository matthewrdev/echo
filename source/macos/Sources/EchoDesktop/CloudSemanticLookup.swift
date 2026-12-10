import Foundation

/// Mirrors the engine's mesh lookup in the dense-cloud grid: a position uses its own
/// cell when it holds four points, otherwise the surrounding 3 × 3 × 3 cells.
struct CloudSemanticLookup {
    private let grid: CloudSemanticGrid
    private let cells: [Int64: Int]

    init(grid: CloudSemanticGrid) {
        self.grid = grid
        var cells: [Int64: Int] = [:]
        cells.reserveCapacity(grid.keys.count)
        for (index, key) in grid.keys.enumerated() { cells[key] = index }
        self.cells = cells
    }

    func label(at point: SIMD3<Double>) -> SemanticLabel {
        let x = Int64((point.x / grid.cellSize).rounded(.down))
        let y = Int64((point.y / grid.cellSize).rounded(.down))
        let z = Int64((point.z / grid.cellSize).rounded(.down))
        let own = gather(x, y, z, radius: 0)
        let evidence = own.points >= 4 ? own : gather(x, y, z, radius: 1)
        guard evidence.points > 0 else { return .unknown }
        return CloudSemanticGrid.classify(
            points: evidence.points, vegetation: evidence.vegetation / Double(evidence.points),
            rock: evidence.rock / Double(evidence.points), multipleViews: evidence.multipleViews)
    }

    private func gather(_ x: Int64, _ y: Int64, _ z: Int64, radius: Int64) -> CloudSemanticEvidence {
        var evidence = CloudSemanticEvidence()
        let offset: Int64 = 1 << 20
        let limit: Int64 = 1 << 21
        for dz in -radius...radius {
            for dy in -radius...radius {
                for dx in -radius...radius {
                    let cx = x + dx + offset
                    let cy = y + dy + offset
                    let cz = z + dz + offset
                    guard cx >= 0, cy >= 0, cz >= 0, cx < limit, cy < limit, cz < limit,
                        let index = cells[(cx << 42) | (cy << 21) | cz]
                    else { continue }
                    let count = Int(grid.counts[index])
                    evidence.points += count
                    evidence.vegetation += Double(grid.vegetation[index]) * Double(count)
                    evidence.rock += Double(grid.rock[index]) * Double(count)
                    evidence.multipleViews = evidence.multipleViews || grid.multipleViews[index]
                }
            }
        }
        return evidence
    }
}
