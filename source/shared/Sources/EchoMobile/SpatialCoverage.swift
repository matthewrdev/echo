import Foundation
import simd

public struct SpatialCoverage: Sendable {
    public let cells: [CoverageCell]
    public let maximum: Double
    public let isSurface: Bool
    public let sampleCount: Int
    public let minimumY: Double
    public let histogram: [Int]

    public init(points: [[Double]], mesh: MobileMesh? = nil, resolution: Int = 24) throws {
        let size = min(48, max(4, resolution))
        var locations: [SIMD3<Double>] = []
        var weights: [Double] = []
        if let mesh {
            func vertex(_ index: Int) -> SIMD3<Double> {
                mesh.positions.withUnsafeBytes { bytes in
                    SIMD3(
                        (0..<3).map { Double(bytes.loadUnaligned(fromByteOffset: index * 12 + $0 * 4, as: Float.self)) }
                    )
                }
            }
            for triangle in 0..<mesh.triangleCount {
                let indices = mesh.indices.withUnsafeBytes { bytes in
                    (0..<3).map { Int(bytes.loadUnaligned(fromByteOffset: triangle * 12 + $0 * 4, as: UInt32.self)) }
                }
                guard indices.allSatisfy({ $0 < mesh.vertexCount }) else { continue }
                let a = vertex(indices[0])
                let b = vertex(indices[1])
                let c = vertex(indices[2])
                let area = simd_length(simd_cross(b - a, c - a)) / 2
                guard area.isFinite, area > 0 else { continue }
                locations.append((a + b + c) / 3)
                weights.append(area)
            }
        } else {
            locations = points.filter { $0.count == 3 && $0.allSatisfy(\.isFinite) }.map { SIMD3($0) }
            weights = Array(repeating: 1, count: locations.count)
        }
        guard !locations.isEmpty else { throw MobileError("No geometry available for coverage.") }
        var minimum = locations[0]
        var maximumPosition = locations[0]
        for point in locations {
            minimum = simd_min(minimum, point)
            maximumPosition = simd_max(maximumPosition, point)
        }
        let extent = maximumPosition - minimum
        let minimumSpan = max(0.001, extent.max() * 0.01)
        let cellX = max(minimumSpan, extent.x) / Double(size)
        let cellZ = max(minimumSpan, extent.z) / Double(size)
        var totals = Array(repeating: 0.0, count: size * size)
        for (index, point) in locations.enumerated() {
            let x = min(size - 1, max(0, Int((point.x - minimum.x) / cellX)))
            let z = min(size - 1, max(0, Int((point.z - minimum.z) / cellZ)))
            totals[z * size + x] += weights[index]
        }
        let peak = totals.max() ?? 0
        maximum = peak
        isSurface = mesh != nil
        sampleCount = locations.count
        minimumY = minimum.y
        cells = totals.enumerated().map { index, value in
            CoverageCell(
                id: index, minimumX: minimum.x + Double(index % size) * cellX,
                minimumZ: minimum.z + Double(index / size) * cellZ, sizeX: cellX, sizeZ: cellZ, value: value)
        }
        var buckets = Array(repeating: 0, count: 5)
        for value in totals { buckets[Self.band(value, maximum: peak)] += 1 }
        histogram = buckets
    }

    public static func band(_ value: Double, maximum: Double) -> Int {
        guard value > 0, maximum > 0 else { return 0 }
        let ratio = value / maximum
        if ratio <= 0.1 { return 1 }
        if ratio <= 0.33 { return 2 }
        if ratio <= 0.66 { return 3 }
        return 4
    }
}
