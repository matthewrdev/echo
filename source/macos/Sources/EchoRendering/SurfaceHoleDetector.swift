import simd

/// Match the reconstruction report on the actual displayed surface, including
/// exports whose UV seams have split a single position into multiple vertices.
package struct SurfaceHoleDetector {
    private let positions: [SIMD3<Double>]
    private let corners: [Int]
    private let twins: [Int]
    private static let open = -1
    private static let invalid = -2

    package static func find(in surface: Surface) throws -> [SurfaceHole] {
        let detector = try SurfaceHoleDetector(surface)
        return try detector.interiorLoops()
    }

    private init(_ surface: Surface) throws {
        var positions: [SIMD3<Double>] = []
        var remap: [Int] = []
        remap.reserveCapacity(surface.vertices.count)
        do {
            // Only exact matches are seams. Even a sub-millimetre crack must survive.
            var ids: [SIMD3<Double>: Int] = [:]
            for (index, vertex) in surface.vertices.enumerated() {
                if index.isMultiple(of: 4096) { try Task.checkCancellation() }
                let point = SIMD3(vertex[0], vertex[1], vertex[2])
                if let id = ids[point] {
                    remap.append(id)
                } else {
                    remap.append(positions.count)
                    ids[point] = positions.count
                    positions.append(point)
                }
            }
        }
        self.positions = positions
        var corners: [Int] = []
        corners.reserveCapacity(surface.faces.count * 3)
        for face in surface.faces {
            for vertex in face { corners.append(remap[vertex]) }
        }
        self.corners = corners
        twins = try Self.pairEdges(corners)
    }

    private static func next(_ edge: Int) -> Int {
        edge % 3 == 2 ? edge - 2 : edge + 1
    }

    private static func pairEdges(_ corners: [Int]) throws -> [Int] {
        var first: [UInt64: Int] = [:]
        first.reserveCapacity(corners.count / 2)
        var twins = [Int](repeating: open, count: corners.count)
        for edge in corners.indices {
            if edge.isMultiple(of: 16384) { try Task.checkCancellation() }
            let a = corners[edge]
            let b = corners[next(edge)]
            let key = UInt64(min(a, b)) << 32 | UInt64(max(a, b))
            guard let other = first[key] else {
                first[key] = edge
                continue
            }
            if twins[other] == open && corners[other] == b {
                twins[edge] = other
                twins[other] = edge
            } else {
                // A winding conflict or a third incident face cannot define a rim.
                if twins[other] >= 0 { twins[twins[other]] = invalid }
                twins[other] = invalid
                twins[edge] = invalid
            }
        }
        return twins
    }

    private func faceNormal(_ face: Int) -> SIMD3<Double> {
        let first = face * 3
        let a = positions[corners[first]]
        return simd_cross(positions[corners[first + 1]] - a, positions[corners[first + 2]] - a)
    }

    private func mainBoundary() throws -> [Int] {
        var visited = [Bool](repeating: false, count: corners.count / 3)
        var pending: [Int] = []
        var largestArea = 0.0
        var result: [Int] = []
        for start in visited.indices where !visited[start] {
            var boundary: [Int] = []
            var area = 0.0
            pending.append(start)
            visited[start] = true
            while let face = pending.popLast() {
                if face.isMultiple(of: 4096) { try Task.checkCancellation() }
                area += simd_length(faceNormal(face))
                for edge in (face * 3)..<(face * 3 + 3) {
                    let twin = twins[edge]
                    if twin == Self.open {
                        boundary.append(edge)
                    } else if twin >= 0 && !visited[twin / 3] {
                        pending.append(twin / 3)
                        visited[twin / 3] = true
                    }
                }
            }
            if area > largestArea {
                largestArea = area
                result = boundary
            }
        }
        return result.sorted()
    }

    private func interiorLoops() throws -> [SurfaceHole] {
        var holes: [SurfaceHole] = []
        var seen = Set<Int>()
        for start in try mainBoundary() where !seen.contains(start) {
            try Task.checkCancellation()
            var edge = start
            var path: [Int] = []
            var offsets: [Int: Int] = [:]
            // Follow the incident face fan at a pinched vertex. Split repeated
            // vertices into simple cycles rather than connecting unrelated rims.
            repeat {
                let vertex = corners[edge]
                if let offset = offsets[vertex] {
                    let cycle = path[offset...]
                    if let hole = describe(cycle) { holes.append(hole) }
                    for item in cycle { offsets.removeValue(forKey: corners[item]) }
                    path.removeSubrange(offset...)
                }
                guard seen.insert(edge).inserted else { break }
                offsets[vertex] = path.count
                path.append(edge)
                edge = Self.next(edge)
                while twins[edge] >= 0 { edge = Self.next(twins[edge]) }
            } while twins[edge] == Self.open
        }
        return holes.sorted { $0.projectedArea > $1.projectedArea }
    }

    private func describe(_ edges: ArraySlice<Int>) -> SurfaceHole? {
        guard edges.count >= 3, let first = edges.first else { return nil }
        let origin = positions[corners[first]]
        var centre = SIMD3<Double>.zero
        var area = SIMD3<Double>.zero
        var adjacent = SIMD3<Double>.zero
        for edge in edges {
            let a = positions[corners[edge]]
            let b = positions[corners[Self.next(edge)]]
            centre += a
            area += simd_cross(a - origin, b - origin)
            let normal = faceNormal(edge / 3)
            let length = simd_length(normal)
            if length > 0 { adjacent += normal / length }
        }
        // An interior rim winds opposite to its surrounding faces. This test
        // works in 3D and is unchanged when the entire mesh winding is flipped.
        guard simd_dot(area, adjacent) < 0 else { return nil }
        centre /= Double(edges.count)
        var radius = 0.0
        for edge in edges { radius = max(radius, simd_distance(centre, positions[corners[edge]])) }
        return SurfaceHole(
            centre: centre, normal: -simd_normalize(area), radius: radius,
            projectedArea: simd_length(area) * 0.5, edges: Array(edges))
    }
}
