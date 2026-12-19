import EchoAtlas
import Foundation

public struct MobileAtlasGeometry: AtlasGeometry {
    public let vertexCount: Int
    public let faces: [[Int]]

    public init(mesh: MobileMesh) {
        vertexCount = mesh.vertexCount
        faces = mesh.indices.withUnsafeBytes { bytes in
            stride(from: 0, to: bytes.count, by: 12).map { offset in
                (0..<3).map { corner in
                    Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + corner * 4, as: UInt32.self)))
                }
            }
        }
    }
}
