import Foundation

public struct ReviewFraming {
    public let centre: [Double]
    public let extent: Double

    public init(points: [[Double]], cameraCentres: [[Double]]) {
        let points = points.filter { $0.count == 3 && $0.allSatisfy(\.isFinite) }
        let cameras = cameraCentres.filter { $0.count == 3 && $0.allSatisfy(\.isFinite) }
        var minimum = [Double](repeating: 0, count: 3)
        var maximum = minimum
        for axis in 0..<3 {
            let values = points.map { $0[axis] }.sorted()
            // Sparse triangulation can leave distant outliers. Fit the central 96%
            // without removing any points from the scene or saved reconstruction.
            let trim = values.count >= 100 ? values.count / 50 : 0
            let core = values.isEmpty ? [] : [values[trim], values[values.count - trim - 1]]
            let framing = core + cameras.map { $0[axis] }
            minimum[axis] = framing.min() ?? 0
            maximum[axis] = framing.max() ?? 0
        }
        centre = (0..<3).map { (minimum[$0] + maximum[$0]) / 2 }
        extent = max(0.01, (0..<3).map { maximum[$0] - minimum[$0] }.max() ?? 0)
    }
}
