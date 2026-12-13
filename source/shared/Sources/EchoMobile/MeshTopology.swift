import Foundation

public struct MeshTopology {
    public let boundaryEdges: Int
    public let nonManifoldEdges: Int

    public init(mesh: MobileMesh) {
        var edges: [UInt64: Int] = [:]
        mesh.indices.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 12) {
                let triangle = (0..<3).map {
                    UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + $0 * 4, as: UInt32.self))
                }
                for corner in 0..<3 {
                    let a = triangle[corner]
                    let b = triangle[(corner + 1) % 3]
                    let key = UInt64(min(a, b)) << 32 | UInt64(max(a, b))
                    edges[key, default: 0] += 1
                }
            }
        }
        boundaryEdges = edges.values.filter { $0 == 1 }.count
        nonManifoldEdges = edges.values.filter { $0 > 2 }.count
    }
}
