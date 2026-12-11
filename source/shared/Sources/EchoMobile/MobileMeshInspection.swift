import Foundation
import simd

public struct MobileMeshInspection: Sendable {
    public let bounds: MobileMeshBounds
    public let surfaceArea: Double
    public let triangles: Int

    public init(mesh: MobileMesh) {
        let vertices = MobileMeshEditing.vertices(mesh)
        var minimum = SIMD3<Double>(repeating: .infinity)
        var maximum = SIMD3<Double>(repeating: -.infinity)
        var area = 0.0
        mesh.indices.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 12) {
                let a = vertices[
                    Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset, as: UInt32.self)))]
                let b = vertices[
                    Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + 4, as: UInt32.self)))]
                let c = vertices[
                    Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + 8, as: UInt32.self)))]
                minimum = simd_min(minimum, simd_min(a, simd_min(b, c)))
                maximum = simd_max(maximum, simd_max(a, simd_max(b, c)))
                area += simd_length(simd_cross(b - a, c - a)) / 2
            }
        }
        bounds = MobileMeshBounds(minimum: minimum, maximum: maximum)
        surfaceArea = area
        triangles = mesh.triangleCount
    }
}
