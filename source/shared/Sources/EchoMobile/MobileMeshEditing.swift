import Foundation
import simd

public enum MobileMeshEditing {
    public static func vertices(_ mesh: MobileMesh) -> [SIMD3<Double>] {
        mesh.positions.withUnsafeBytes { bytes in
            stride(from: 0, to: bytes.count, by: 12).map { offset in
                SIMD3<Double>(
                    (0..<3).map { component in
                        Double(
                            Float(
                                bitPattern: UInt32(
                                    littleEndian: bytes.loadUnaligned(
                                        fromByteOffset: offset + component * 4, as: UInt32.self))))
                    })
            }
        }
    }

    public static func crop(_ mesh: MobileMesh, bounds: MobileMeshBounds) throws -> MobileMesh {
        let positions = vertices(mesh)
        var indices = Data()
        mesh.indices.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 12) {
                let included = (0..<3).allSatisfy { corner in
                    let index = Int(
                        UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + corner * 4, as: UInt32.self)))
                    return bounds.contains(positions[index])
                }
                if included { indices.append(mesh.indices.subdata(in: offset..<(offset + 12))) }
            }
        }
        guard !indices.isEmpty else { throw MobileError("This crop removes every triangle. Expand the box.") }
        return replacing(mesh, indices: indices)
    }

    public static func replacing(_ mesh: MobileMesh, indices: Data? = nil, texture: Data? = nil) -> MobileMesh {
        let indices = indices ?? mesh.indices
        return MobileMesh(
            positions: mesh.positions, textureCoordinates: mesh.textureCoordinates, indices: indices,
            texture: texture ?? mesh.texture, vertexCount: mesh.vertexCount, triangleCount: indices.count / 12)
    }

    public static func normals(_ mesh: MobileMesh) -> Data {
        let vertices = vertices(mesh)
        var values = [SIMD3<Double>](repeating: .zero, count: vertices.count)
        mesh.indices.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 12) {
                let corners = (0..<3).map {
                    Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + $0 * 4, as: UInt32.self)))
                }
                let normal = simd_cross(
                    vertices[corners[1]] - vertices[corners[0]], vertices[corners[2]] - vertices[corners[0]])
                for index in corners { values[index] += normal }
            }
        }
        var data = Data()
        for normal in values {
            let length = simd_length(normal)
            let value = length > 0 ? normal / length : SIMD3(0, 1, 0)
            for component in [value.x, value.y, value.z] {
                var word = Float(component).bitPattern.littleEndian
                withUnsafeBytes(of: &word) { data.append(contentsOf: $0) }
            }
        }
        return data
    }
}
