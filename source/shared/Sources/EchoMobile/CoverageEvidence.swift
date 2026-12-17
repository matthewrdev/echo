import Foundation
import simd

public struct CoverageEvidence: Sendable {
    public let positions: [SIMD3<Double>]
    public let bands: [Int]
    public let cellSize: Double
    public let counts: [Int]

    public init(review: DesktopReview, metric: CoverageMetric) throws {
        try review.validate()
        let positions = review.points.map { SIMD3<Double>($0) }
        guard let first = positions.first else { throw MobileError("No saved points are available for coverage.") }
        var minimum = first
        var maximum = first
        for point in positions {
            minimum = simd_min(minimum, point)
            maximum = simd_max(maximum, point)
        }
        let extent = (maximum - minimum).max()
        let photoMetric = metric == .localPhotos || metric == .resolution || metric == .viewingAngle
        let metricScale = review.georeferenced && !review.frame.contains("arbitrary")
        let cellSize = photoMetric && metricScale ? min(3, max(0.000001, extent / 64)) : max(0.000001, extent / 32)
        let keys = positions.map { SIMD3<Int64>(floor(($0 - minimum) / cellSize)) }
        var density: [SIMD3<Int64>: Int] = [:]
        for key in keys { density[key, default: 0] += 1 }
        let peak = Double(density.values.max() ?? 1)
        let samples = Dictionary(uniqueKeysWithValues: PhotoSupportSample.samples(in: review).map { ($0.id, $0) })
        var localPhotos: [SIMD3<Int64>: Set<String>] = [:]
        if metric == .localPhotos {
            for sample in samples.values {
                localPhotos[keys[sample.id], default: []].formUnion(sample.photoIDs)
            }
        }
        let cameras = Dictionary(uniqueKeysWithValues: review.cameras.map { ($0.id, $0) })
        let bands = positions.indices.map { index in
            switch metric {
            case .density:
                let ratio = Double(density[keys[index]] ?? 0) / peak
                return ratio < 0.1 ? 1 : ratio < 0.33 ? 2 : 3
            case .photoCount:
                guard let sample = samples[index] else { return 0 }
                return min(3, sample.photoIDs.count)
            case .viewingAngle:
                guard let sample = samples[index], sample.photoIDs.count >= 2 else { return 0 }
                return sample.angleDegrees < 5 ? 1 : sample.angleDegrees < 15 ? 2 : 3
            case .localPhotos:
                guard let count = localPhotos[keys[index]]?.count else { return 0 }
                return count < 3 ? 1 : count < 5 ? 2 : 3
            case .resolution:
                guard metricScale, let sample = samples[index] else { return 0 }
                let detail = sample.photoIDs.compactMap { id -> Double? in
                    guard let camera = cameras[id], let focal = camera.focalPixels, focal.isFinite, focal > 0 else {
                        return nil
                    }
                    let distance = simd_distance(SIMD3<Double>(camera.centre), sample.position)
                    return distance > 1e-8 ? focal / distance : nil
                }.sorted(by: >)
                guard detail.count >= 2 else { return 0 }
                return detail[1] < 10 ? 1 : detail[1] < 25 ? 2 : 3
            case .confidence:
                guard let value = review.pointConfidence?[index] else { return 0 }
                return value < 0.33 ? 1 : value < 0.66 ? 2 : 3
            }
        }
        self.positions = positions
        self.cellSize = cellSize
        self.bands = bands
        counts = (0..<4).map { band in bands.filter { $0 == band }.count }
    }

    /// Bounded nearest-cell evidence on the surface; never extrapolate to distant or missing surfaces.
    public func surfaceBands(mesh: MobileMesh) throws -> [Int] {
        let origin = positions[0]
        let radius = cellSize * 1.75
        var cells: [SIMD3<Int64>: [Int]] = [:]
        for index in positions.indices {
            let key = SIMD3<Int64>(floor((positions[index] - origin) / cellSize))
            cells[key, default: []].append(index)
        }
        var cachedBands: [SIMD3<Int64>: Int] = [:]
        return try mesh.indices.withUnsafeBytes { indices in
            try mesh.positions.withUnsafeBytes { vertices in
                try (0..<mesh.triangleCount).map { triangle in
                    if triangle.isMultiple(of: 4096) { try Task.checkCancellation() }
                    var centre = SIMD3<Double>.zero
                    for corner in 0..<3 {
                        let index = Int(
                            indices.loadUnaligned(fromByteOffset: triangle * 12 + corner * 4, as: UInt32.self))
                        guard index < mesh.vertexCount else { throw MobileError("Invalid mesh index.") }
                        centre +=
                            SIMD3(
                                (0..<3).map {
                                    Double(vertices.loadUnaligned(fromByteOffset: index * 12 + $0 * 4, as: Float.self))
                                }) / 3
                    }
                    let key = SIMD3<Int64>(floor((centre - origin) / cellSize))
                    if let cached = cachedBands[key] { return cached }
                    let cellCentre = origin + (SIMD3<Double>(key) + SIMD3(repeating: 0.5)) * cellSize
                    var nearest = radius * radius
                    var band = 0
                    for x in -2...2 {
                        for y in -2...2 {
                            for z in -2...2 {
                                for index in cells[key &+ SIMD3(Int64(x), Int64(y), Int64(z))] ?? [] {
                                    let distance = simd_length_squared(positions[index] - cellCentre)
                                    if distance < nearest {
                                        nearest = distance
                                        band = bands[index]
                                    }
                                }
                            }
                        }
                    }
                    cachedBands[key] = band
                    return band
                }
            }
        }
    }
}
