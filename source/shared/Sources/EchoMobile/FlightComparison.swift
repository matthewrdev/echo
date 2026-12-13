import Foundation
import simd

public struct FlightComparison: Sendable {
    public let meanDeviation: Double
    public let maximumDeviation: Double
    public let p95Deviation: Double
    public let withinTolerance: Double
    public let plannedRouteVisited: Double
    public let sampleCount: Int
    public let distances: [Double]
    public let sampledActual: [FlightCoordinate]

    public init(plan: FlightDocument, actual: FlightDocument, tolerance: Double) throws {
        let routes = plan.geometries.filter { $0.kind == "line" && $0.coordinates.count >= 2 }.map(\.coordinates)
        let actualLines = actual.geometries.filter { $0.kind == "line" && $0.coordinates.count >= 2 }.map(\.coordinates)
        let allActual =
            actualLines.isEmpty
            ? actual.geometries.filter { $0.kind == "point" }.flatMap(\.coordinates) : actualLines.flatMap { $0 }
        guard let origin = routes.first?.first, !allActual.isEmpty, tolerance.isFinite, tolerance > 0 else {
            throw MobileError("Import a planned route and an actual track or capture locations to compare.")
        }
        guard routes.reduce(0, { $0 + $1.count }) <= 10000, allActual.count <= 10000 else {
            throw MobileError("Split long flights before comparing (10,000 points per track maximum).")
        }
        let latitudeScale = 111195.0802
        let longitudeScale = latitudeScale * cos(origin.latitude * .pi / 180)
        func project(_ p: FlightCoordinate) throws -> SIMD2<Double> {
            var longitude = p.longitude - origin.longitude
            if longitude > 180 { longitude -= 360 }
            if longitude < -180 { longitude += 360 }
            let point = SIMD2(longitude * longitudeScale, (p.latitude - origin.latitude) * latitudeScale)
            guard abs(origin.latitude) < 85, simd_length(point) <= 100000 else {
                throw MobileError("Compare flights within 100 km of one another and below 85° latitude.")
            }
            return point
        }
        let planned = try routes.map { try $0.map(project) }
        let actualPaths = try actualLines.map { try $0.map(project) }
        let strideSize = max(1, Int(ceil(Double(allActual.count) / 2000)))
        let sample = stride(from: 0, to: allActual.count, by: strideSize).map { allActual[$0] }
        let points = try sample.map(project)
        func distance(_ point: SIMD2<Double>, _ paths: [[SIMD2<Double>]]) -> Double {
            var best = Double.infinity
            for path in paths {
                for index in 1..<path.count {
                    let a = path[index - 1]
                    let delta = path[index] - a
                    let length = simd_length_squared(delta)
                    let fraction = length > 0 ? min(1, max(0, simd_dot(point - a, delta) / length)) : 0
                    best = min(best, simd_length(point - a - delta * fraction))
                }
            }
            return best
        }
        let distances = try points.enumerated().map { index, point in
            if index.isMultiple(of: 32) { try Task.checkCancellation() }
            return distance(point, planned)
        }
        let sorted = distances.sorted()
        meanDeviation = distances.reduce(0, +) / Double(distances.count)
        maximumDeviation = sorted.last!
        p95Deviation = sorted[min(sorted.count - 1, Int(Double(sorted.count - 1) * 0.95))]
        withinTolerance = Double(distances.filter { $0 <= tolerance }.count) / Double(distances.count)
        var visited = 0.0
        var total = 0.0
        let totalLength = planned.reduce(0.0) { sum, path in
            sum + zip(path, path.dropFirst()).reduce(0.0) { $0 + simd_distance($1.0, $1.1) }
        }
        let spacing = max(tolerance / 2, totalLength / 2000)
        for path in planned {
            for index in 1..<path.count {
                try Task.checkCancellation()
                let a = path[index - 1]
                let delta = path[index] - a
                let count = max(1, Int(ceil(simd_length(delta) / spacing)))
                for step in 0..<count {
                    let point = a + delta * (Double(step) + 0.5) / Double(count)
                    let separation =
                        actualPaths.isEmpty
                        ? points.map { simd_distance($0, point) }.min()! : distance(point, actualPaths)
                    let weight = simd_length(delta) / Double(count)
                    if separation <= tolerance { visited += weight }
                    total += weight
                }
            }
        }
        plannedRouteVisited = total > 0 ? Double(visited) / Double(total) : 0
        sampleCount = points.count
        self.distances = distances
        sampledActual = sample
    }
}
