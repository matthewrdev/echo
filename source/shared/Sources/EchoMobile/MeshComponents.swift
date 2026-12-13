import Foundation

public enum MeshComponents {
    public static func retainingLargest(_ mesh: MobileMesh) throws -> MobileMesh {
        guard mesh.vertexCount >= 0, mesh.positions.count == mesh.vertexCount * 12,
            mesh.indices.count.isMultiple(of: 12)
        else { throw MobileError("Invalid mesh buffers.") }
        var parent = Array(0..<mesh.vertexCount)
        var firstVertex: [SIMD3<Double>: Int] = [:]
        for (index, point) in MobileMeshEditing.vertices(mesh).enumerated() {
            guard point.x.isFinite, point.y.isFinite, point.z.isFinite else {
                throw MobileError("Invalid mesh coordinates.")
            }
            if let original = firstVertex[point] { parent[index] = original } else { firstVertex[point] = index }
        }
        func root(_ vertex: Int) -> Int {
            var current = vertex
            while parent[current] != current {
                parent[current] = parent[parent[current]]
                current = parent[current]
            }
            return current
        }
        let indices = mesh.indices.withUnsafeBytes { bytes in
            stride(from: 0, to: bytes.count, by: 4).map {
                Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: $0, as: UInt32.self)))
            }
        }
        guard indices.count.isMultiple(of: 3), indices.allSatisfy({ $0 < mesh.vertexCount }) else {
            throw MobileError("Invalid mesh triangle indices.")
        }
        for offset in stride(from: 0, to: indices.count, by: 3) {
            let a = root(indices[offset])
            parent[root(indices[offset + 1])] = a
            parent[root(indices[offset + 2])] = a
        }
        var counts: [Int: Int] = [:]
        for offset in stride(from: 0, to: indices.count, by: 3) { counts[root(indices[offset]), default: 0] += 1 }
        guard let largest = counts.keys.sorted().max(by: { counts[$0]! < counts[$1]! }) else {
            throw MobileError("The model has no triangles.")
        }
        var retained = Data()
        for offset in stride(from: 0, to: indices.count, by: 3) where root(indices[offset]) == largest {
            retained.append(mesh.indices.subdata(in: (offset * 4)..<((offset + 3) * 4)))
        }
        return MobileMeshEditing.replacing(mesh, indices: retained)
    }
}
