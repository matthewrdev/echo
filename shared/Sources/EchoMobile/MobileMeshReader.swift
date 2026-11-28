import Foundation

public struct MobileMeshReader {
    public init() {}

    public func read(_ url: URL) throws -> MobileMesh {
        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size > 0, size <= 100 * 1024 * 1024 else {
            throw MobileError("Mobile models must be no larger than 100 MB.")
        }
        let data = try Data(contentsOf: url, options: .mappedIfSafe)
        func word(_ offset: Int) throws -> Int {
            guard offset >= 0, offset <= data.count - 4 else { throw MobileError("Truncated model.") }
            return data.withUnsafeBytes {
                Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: offset, as: UInt32.self)))
            }
        }
        guard try word(0) == 0x4654_6c67, try word(4) == 2, try word(8) == data.count,
            try word(16) == 0x4e4f_534a
        else { throw MobileError("Expected an Echo GLB 2 model.") }
        let jsonLength = try word(12)
        guard jsonLength >= 2, jsonLength <= min(4 * 1024 * 1024, data.count - 28),
            try word(24 + jsonLength) == 0x004e_4942
        else { throw MobileError("Invalid model chunks.") }
        let binary = 28 + jsonLength
        let binaryLength = try word(20 + jsonLength)
        guard binaryLength == data.count - binary,
            let root = try JSONSerialization.jsonObject(with: data.subdata(in: 20..<(20 + jsonLength)))
                as? [String: Any],
            let views = root["bufferViews"] as? [[String: Any]],
            let accessors = root["accessors"] as? [[String: Any]],
            let meshes = root["meshes"] as? [[String: Any]], meshes.count == 1,
            let primitives = meshes[0]["primitives"] as? [[String: Any]], primitives.count == 1,
            let primitive = primitives.first,
            let attributes = primitive["attributes"] as? [String: Int],
            let position = attributes["POSITION"], let uv = attributes["TEXCOORD_0"],
            let indices = primitive["indices"] as? Int,
            (primitive["mode"] as? Int ?? 4) == 4
        else { throw MobileError("Unsupported Echo model profile.") }
        if let nodes = root["nodes"] as? [[String: Any]],
            nodes.contains(where: { node in ["matrix", "translation", "rotation", "scale"].contains { node[$0] != nil }
            })
        {
            throw MobileError("Transformed models must be flattened on the desktop before mobile viewing.")
        }
        func buffer(_ index: Int) throws -> Data {
            guard views.indices.contains(index), let length = views[index]["byteLength"] as? Int else {
                throw MobileError("Invalid model buffer.")
            }
            let view = views[index]
            let offset = view["byteOffset"] as? Int ?? 0
            guard (view["buffer"] as? Int ?? 0) == 0, offset >= 0, length >= 0,
                offset <= binaryLength, length <= binaryLength - offset
            else {
                throw MobileError("Model buffer exceeds its bounds.")
            }
            return data.subdata(in: (binary + offset)..<(binary + offset + length))
        }
        func accessor(_ index: Int, type: String, component: Int, width: Int, limit: Int) throws -> Data {
            guard accessors.indices.contains(index) else { throw MobileError("Invalid model accessor.") }
            let entry = accessors[index]
            guard entry["type"] as? String == type, entry["componentType"] as? Int == component,
                entry["sparse"] == nil, let view = entry["bufferView"] as? Int, views.indices.contains(view),
                let count = entry["count"] as? Int, count > 0, count <= limit,
                (views[view]["byteStride"] as? Int ?? width) == width
            else {
                throw MobileError("Model exceeds the mobile limit of 500,000 triangles or uses an unsupported layout.")
            }
            let content = try buffer(view)
            let offset = entry["byteOffset"] as? Int ?? 0
            guard offset >= 0, offset <= content.count, count <= (content.count - offset) / width else {
                throw MobileError("Model accessor exceeds its bounds.")
            }
            return content.subdata(in: offset..<(offset + count * width))
        }
        let positions = try accessor(position, type: "VEC3", component: 5126, width: 12, limit: 1_000_000)
        let coordinates = try accessor(uv, type: "VEC2", component: 5126, width: 8, limit: 1_000_000)
        let elements = try accessor(indices, type: "SCALAR", component: 5125, width: 4, limit: 1_500_000)
        let vertices = positions.count / 12
        guard coordinates.count / 8 == vertices, elements.count.isMultiple(of: 12) else {
            throw MobileError("Invalid model geometry.")
        }
        for values in [positions, coordinates] {
            let valid = values.withUnsafeBytes { bytes in
                stride(from: 0, to: bytes.count, by: 4).allSatisfy {
                    let value = Float(
                        bitPattern: UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: $0, as: UInt32.self)))
                    return value.isFinite && abs(value) < 1e10
                }
            }
            guard valid else { throw MobileError("Invalid model coordinates.") }
        }
        let validIndices = elements.withUnsafeBytes { bytes in
            stride(from: 0, to: bytes.count, by: 4).allSatisfy {
                Int(UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: $0, as: UInt32.self))) < vertices
            }
        }
        guard validIndices,
            let materials = root["materials"] as? [[String: Any]],
            let material = primitive["material"] as? Int, materials.indices.contains(material),
            let pbr = materials[material]["pbrMetallicRoughness"] as? [String: Any],
            let colour = pbr["baseColorTexture"] as? [String: Any],
            let texture = colour["index"] as? Int,
            let textures = root["textures"] as? [[String: Any]], textures.indices.contains(texture),
            let source = textures[texture]["source"] as? Int,
            let images = root["images"] as? [[String: Any]], images.indices.contains(source),
            let imageView = images[source]["bufferView"] as? Int
        else { throw MobileError("Invalid model texture or indices.") }
        return MobileMesh(
            positions: positions, textureCoordinates: coordinates, indices: elements,
            texture: try buffer(imageView), vertexCount: vertices, triangleCount: elements.count / 12)
    }
}
