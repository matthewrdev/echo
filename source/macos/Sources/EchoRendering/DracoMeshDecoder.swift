import EchoDracoCodec
import Foundation

struct DracoMeshDecoder {
    func decode(
        _ data: Data, attributes: [String: Int], vertices: Int, indices: Int
    ) throws -> GlbMeshData {
        guard let position = attributes["POSITION"].flatMap(UInt32.init(exactly:)),
            let uv = attributes["TEXCOORD_0"].flatMap(UInt32.init(exactly:)),
            let vertexCount = UInt32(exactly: vertices), let indexCount = UInt32(exactly: indices)
        else { throw ModelRenderError(message: "Invalid Draco attributes or mesh counts.") }
        var decoded = EchoDracoDecodedMesh()
        defer { echo_draco_release_mesh(&decoded) }
        let status = data.withUnsafeBytes { bytes in
            echo_draco_decode_mesh(bytes.baseAddress, bytes.count, position, uv, vertexCount, indexCount, &decoded)
        }
        guard status == 0, let positions = decoded.positions, let uvs = decoded.uvs, let indices = decoded.indices
        else {
            throw ModelRenderError(message: "Cannot decode Draco mesh: invalid geometry, attributes or vertex counts.")
        }
        return GlbMeshData(
            vertices: (0..<Int(decoded.vertices)).map { index in
                (0..<3).map { Double(positions[index * 3 + $0]) }
            },
            uvs: (0..<Int(decoded.vertices)).map { index in
                (0..<2).map { Double(uvs[index * 2 + $0]) }
            },
            indices: (0..<Int(decoded.indexCount)).map { Int(indices[$0]) })
    }
}
