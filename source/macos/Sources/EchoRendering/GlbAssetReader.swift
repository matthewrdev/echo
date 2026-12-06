import AppKit

package final class GlbAssetReader {
    package init() {}

    package func inspect(_ url: URL) throws -> GlbInformation {
        let container = try GlbContainer(data: Data(contentsOf: url, options: .mappedIfSafe))
        return try GlbInformationBuilder.build(container)
    }

    package func read(_ url: URL) throws -> GlbAsset {
        let container = try GlbContainer(data: Data(contentsOf: url, options: .mappedIfSafe))
        let data = container.data
        let binary = container.binaryRange.lowerBound
        let root = container.root
        func integer(_ offset: Int) throws -> Int {
            guard offset >= binary, offset <= container.binaryRange.upperBound - 4 else {
                throw ModelRenderError(message: "GLB accessor exceeds its binary chunk.")
            }
            return data.withUnsafeBytes {
                Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: offset, as: UInt32.self)))
            }
        }
        guard
            let meshes = root["meshes"] as? [[String: Any]],
            let primitives = meshes.first?["primitives"] as? [[String: Any]],
            let primitive = primitives.first,
            let attributes = primitive["attributes"] as? [String: Int],
            let accessors = root["accessors"] as? [[String: Any]],
            let views = root["bufferViews"] as? [[String: Any]],
            let positionIndex = attributes["POSITION"], let uvIndex = attributes["TEXCOORD_0"],
            let indexIndex = primitive["indices"] as? Int
        else {
            throw ModelRenderError(message: "Unsupported GLB mesh profile.")
        }

        func accessor(_ index: Int, components: Int, componentType: Int) throws -> [[Double]] {
            guard accessors.indices.contains(index),
                let viewIndex = accessors[index]["bufferView"] as? Int, views.indices.contains(viewIndex),
                let count = accessors[index]["count"] as? Int, count >= 0,
                accessors[index]["componentType"] as? Int == componentType
            else {
                throw ModelRenderError(message: "Unsupported GLB accessor.")
            }
            let view = views[viewIndex]
            let offset = binary + (view["byteOffset"] as? Int ?? 0) + (accessors[index]["byteOffset"] as? Int ?? 0)
            let stride = view["byteStride"] as? Int ?? components * 4
            guard stride >= components * 4, offset >= 0, offset <= data.count,
                count <= (data.count - offset) / stride
            else { throw ModelRenderError(message: "GLB accessor exceeds its buffer.") }
            return try (0..<count).map { row in
                try (0..<components).map { column in
                    let bits = UInt32(try integer(offset + row * stride + column * 4))
                    return componentType == 5126 ? Double(Float(bitPattern: bits)) : Double(bits)
                }
            }
        }

        let mesh: GlbMeshData
        let extensions = primitive["extensions"] as? [String: Any]
        if let compressed = extensions?["KHR_draco_mesh_compression"] {
            guard let draco = compressed as? [String: Any],
                let viewIndex = draco["bufferView"] as? Int, views.indices.contains(viewIndex),
                let mapping = draco["attributes"] as? [String: Int],
                accessors.indices.contains(positionIndex), accessors.indices.contains(uvIndex),
                accessors.indices.contains(indexIndex),
                let vertexCount = accessors[positionIndex]["count"] as? Int,
                accessors[uvIndex]["count"] as? Int == vertexCount,
                let indexCount = accessors[indexIndex]["count"] as? Int,
                accessors[positionIndex]["type"] as? String == "VEC3",
                accessors[uvIndex]["type"] as? String == "VEC2",
                accessors[indexIndex]["type"] as? String == "SCALAR",
                (primitive["mode"] as? Int ?? 4) == 4,
                (views[viewIndex]["buffer"] as? Int ?? 0) == 0,
                let length = views[viewIndex]["byteLength"] as? Int
            else { throw ModelRenderError(message: "Unsupported Draco GLB mesh profile.") }
            let offset = views[viewIndex]["byteOffset"] as? Int ?? 0
            let binaryLength = container.binaryRange.count
            guard offset >= 0, length > 0, binaryLength <= data.count - binary,
                offset <= binaryLength, length <= binaryLength - offset
            else { throw ModelRenderError(message: "Draco buffer view exceeds the GLB binary chunk.") }
            mesh = try DracoMeshDecoder().decode(
                data.subdata(in: (binary + offset)..<(binary + offset + length)),
                attributes: mapping, vertices: vertexCount, indices: indexCount)
        } else {
            mesh = try GlbMeshData(
                vertices: accessor(positionIndex, components: 3, componentType: 5126),
                uvs: accessor(uvIndex, components: 2, componentType: 5126),
                indices: accessor(indexIndex, components: 1, componentType: 5125).map { Int($0[0]) })
        }
        let vertices = mesh.vertices
        let uvs = mesh.uvs
        let indices = mesh.indices
        guard indices.count.isMultiple(of: 3), indices.allSatisfy({ vertices.indices.contains($0) }),
            uvs.count == vertices.count,
            let materials = root["materials"] as? [[String: Any]],
            let materialIndex = primitive["material"] as? Int, materials.indices.contains(materialIndex),
            let pbr = materials[materialIndex]["pbrMetallicRoughness"] as? [String: Any],
            let baseColour = pbr["baseColorTexture"] as? [String: Any],
            let textureIndex = baseColour["index"] as? Int,
            let textures = root["textures"] as? [[String: Any]], textures.indices.contains(textureIndex),
            let sourceIndex = textures[textureIndex]["source"] as? Int,
            let images = root["images"] as? [[String: Any]], images.indices.contains(sourceIndex),
            let imageIndex = images[sourceIndex]["bufferView"] as? Int,
            views.indices.contains(imageIndex), let imageLength = views[imageIndex]["byteLength"] as? Int
        else {
            throw ModelRenderError(message: "Invalid GLB geometry or texture.")
        }
        let imageStart = binary + (views[imageIndex]["byteOffset"] as? Int ?? 0)
        guard imageStart >= 0, imageLength >= 0, imageStart <= data.count - imageLength,
            let image = NSImage(data: data.subdata(in: imageStart..<(imageStart + imageLength)))
        else {
            throw ModelRenderError(message: "Cannot decode GLB texture.")
        }
        let faces = stride(from: 0, to: indices.count, by: 3).map { Array(indices[$0..<($0 + 3)]) }
        return GlbAsset(surface: Surface(vertices: vertices, faces: faces, sourceImages: []), uvs: uvs, image: image)
    }
}
