import SceneKit
import simd

struct MeshBoundaryAnalyzer {
    func analyze(_ parts: [DiagnosticMeshPart], limit: Int) throws -> MeshBoundaryReport {
        let count = parts.reduce(0) { total, part in
            total + part.elements.filter { $0.primitiveType == .triangles }.reduce(0) { $0 + $1.primitiveCount }
        }
        guard count > 0, count <= 3_000_000 else {
            throw NSError(
                domain: "EchoDiagnostics", code: 1,
                userInfo: [
                    NSLocalizedDescriptionKey:
                        "Boundary inspection requires 1–3,000,000 visible triangles. Select a mesh or coarser LOD."
                ])
        }
        var positions: [SIMD3<Double>] = []
        var welded: [SIMD3<Double>: UInt32] = [:]
        var edges: [UInt64] = []
        edges.reserveCapacity(count * 3)
        var degenerate = 0
        for part in parts {
            let source = part.vertices
            guard source.usesFloatComponents, source.componentsPerVector >= 3,
                source.bytesPerComponent == 4 || source.bytesPerComponent == 8
            else {
                throw CocoaError(.fileReadCorruptFile)
            }
            var indices: [UInt32] = []
            indices.reserveCapacity(source.vectorCount)
            try source.data.withUnsafeBytes { raw in
                for index in 0..<source.vectorCount {
                    let start = source.dataOffset + index * source.dataStride
                    guard start >= 0, start + 3 * source.bytesPerComponent <= raw.count else {
                        throw CocoaError(.fileReadCorruptFile)
                    }
                    func value(_ component: Int) -> Double {
                        let offset = start + component * source.bytesPerComponent
                        return source.bytesPerComponent == 4
                            ? Double(raw.loadUnaligned(fromByteOffset: offset, as: Float.self))
                            : raw.loadUnaligned(fromByteOffset: offset, as: Double.self)
                    }
                    let local = SIMD4<Double>(value(0), value(1), value(2), 1)
                    let transform = simd_double4x4(
                        SIMD4<Double>(part.transform.columns.0), SIMD4<Double>(part.transform.columns.1),
                        SIMD4<Double>(part.transform.columns.2), SIMD4<Double>(part.transform.columns.3))
                    let world = transform * local
                    let position = SIMD3<Double>(world.x, world.y, world.z)
                    guard position.x.isFinite, position.y.isFinite, position.z.isFinite else {
                        throw CocoaError(.fileReadCorruptFile)
                    }
                    if let existing = welded[position] {
                        indices.append(existing)
                    } else {
                        let next = UInt32(positions.count)
                        welded[position] = next
                        positions.append(position)
                        indices.append(next)
                    }
                }
            }
            for element in part.elements where element.primitiveType == .triangles {
                try element.data.withUnsafeBytes { raw in
                    guard [1, 2, 4].contains(element.bytesPerIndex),
                        element.primitiveCount * 3 * element.bytesPerIndex <= raw.count
                    else {
                        throw CocoaError(.fileReadCorruptFile)
                    }
                    func vertex(_ index: Int) throws -> UInt32 {
                        let offset = index * element.bytesPerIndex
                        let value: Int
                        switch element.bytesPerIndex {
                        case 1: value = Int(raw.loadUnaligned(fromByteOffset: offset, as: UInt8.self))
                        case 2: value = Int(raw.loadUnaligned(fromByteOffset: offset, as: UInt16.self))
                        default: value = Int(raw.loadUnaligned(fromByteOffset: offset, as: UInt32.self))
                        }
                        guard indices.indices.contains(value) else { throw CocoaError(.fileReadCorruptFile) }
                        return indices[value]
                    }
                    for face in 0..<element.primitiveCount {
                        let a = try vertex(face * 3)
                        let b = try vertex(face * 3 + 1)
                        let c = try vertex(face * 3 + 2)
                        if a == b || b == c || c == a {
                            degenerate += 1
                            continue
                        }
                        for edge in [key(a, b), key(b, c), key(c, a)] { edges.append(edge) }
                    }
                }
            }
        }
        edges.sort()
        var adjacency: [UInt32: [UInt32]] = [:]
        var boundaryCount = 0
        var nonManifold = 0
        var offset = 0
        while offset < edges.count {
            let edge = edges[offset]
            var end = offset + 1
            while end < edges.count, edges[end] == edge { end += 1 }
            if end - offset == 1 {
                let a = UInt32(edge >> 32)
                let b = UInt32(truncatingIfNeeded: edge)
                adjacency[a, default: []].append(b)
                adjacency[b, default: []].append(a)
                boundaryCount += 1
            } else if end - offset > 2 {
                nonManifold += 1
            }
            offset = end
        }
        var visited: Set<UInt32> = []
        var components: [MeshBoundaryComponent] = []
        for start in adjacency.keys.sorted() where !visited.contains(start) {
            var stack = [start]
            visited.insert(start)
            var minimum = positions[Int(start)]
            var maximum = minimum
            var edgeCount = 0
            var perimeter = 0.0
            var closed = true
            while let current = stack.popLast() {
                let p = positions[Int(current)]
                minimum = simd_min(minimum, p)
                maximum = simd_max(maximum, p)
                let neighbours = adjacency[current] ?? []
                closed = closed && neighbours.count == 2
                edgeCount += neighbours.count
                for next in neighbours {
                    perimeter += simd_distance(p, positions[Int(next)])
                    if visited.insert(next).inserted { stack.append(next) }
                }
            }
            components.append(
                MeshBoundaryComponent(
                    edgeCount: edgeCount / 2, closedLoop: closed, perimeter: perimeter / 2,
                    centre: array((minimum + maximum) / 2), bounds: [array(minimum), array(maximum)]))
        }
        components.sort { $0.perimeter > $1.perimeter }
        return MeshBoundaryReport(
            triangleCount: count, weldedVertexCount: positions.count, boundaryEdgeCount: boundaryCount,
            nonManifoldEdgeCount: nonManifold, degenerateTriangleCount: degenerate,
            componentCount: components.count, components: Array(components.prefix(limit)))
    }

    private func key(_ a: UInt32, _ b: UInt32) -> UInt64 {
        (UInt64(min(a, b)) << 32) | UInt64(max(a, b))
    }

    private func array(_ p: SIMD3<Double>) -> [Double] { [p.x, p.y, p.z] }
}
