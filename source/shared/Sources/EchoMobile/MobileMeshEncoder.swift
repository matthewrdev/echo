import Foundation

public struct MobileMeshEncoder {
    public init() {}

    public func encode(_ mesh: MobileMesh, sourceBytes: Data, textureMimeType: String, clearGeoreference: Bool = false)
        throws -> Data
    {
        guard sourceBytes.count >= 20 else { throw MobileError("Invalid source model.") }
        let length = sourceBytes.withUnsafeBytes {
            Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)))
        }
        guard length <= sourceBytes.count - 20,
            var root = try JSONSerialization.jsonObject(with: sourceBytes.subdata(in: 20..<(20 + length)))
                as? [String: Any]
        else { throw MobileError("Invalid source model metadata.") }
        if var extras = root["extras"] as? [String: Any] {
            extras.removeValue(forKey: "echo")
            root["extras"] = extras.isEmpty ? nil : extras
        }
        if clearGeoreference {
            root.removeValue(forKey: "extras")
            root.removeValue(forKey: "extensions")
        }
        return try encode(mesh, metadata: root, textureMimeType: textureMimeType, unlit: true)
    }

    func encodeScan(_ mesh: MobileMesh) throws -> Data {
        try encode(
            mesh,
            metadata: [
                "asset": ["version": "2.0", "generator": "Echo LiDAR"],
                "extras": ["units": "metres", "frame": "ARKit local, Y up"],
            ], textureMimeType: "image/png", unlit: false)
    }

    private func encode(_ mesh: MobileMesh, metadata: [String: Any], textureMimeType: String, unlit: Bool) throws
        -> Data
    {
        var root = metadata
        var binary = Data()
        var views: [[String: Any]] = []
        // Views follow the desktop export: normals sit before the texture, which stays last.
        let normals = MobileMeshEditing.normals(mesh)
        for data in [mesh.positions, mesh.textureCoordinates, mesh.indices, normals, mesh.texture] {
            views.append(["buffer": 0, "byteOffset": binary.count, "byteLength": data.count])
            binary.append(data)
            while !binary.count.isMultiple(of: 4) { binary.append(0) }
        }
        // Accessor bounds include all retained vertices, including unused crop vertices.
        let vertices = MobileMeshEditing.vertices(mesh)
        let minimum = (0..<3).map { axis in vertices.map { $0[axis] }.min() ?? 0 }
        let maximum = (0..<3).map { axis in vertices.map { $0[axis] }.max() ?? 0 }
        root["buffers"] = [["byteLength": binary.count]]
        root["bufferViews"] = views
        root["accessors"] = [
            [
                "bufferView": 0, "componentType": 5126, "count": mesh.vertexCount, "type": "VEC3", "min": minimum,
                "max": maximum,
            ],
            ["bufferView": 1, "componentType": 5126, "count": mesh.vertexCount, "type": "VEC2"],
            ["bufferView": 2, "componentType": 5125, "count": mesh.triangleCount * 3, "type": "SCALAR"],
            ["bufferView": 3, "componentType": 5126, "count": mesh.vertexCount, "type": "VEC3"],
        ]
        let attributes = ["POSITION": 0, "NORMAL": 3, "TEXCOORD_0": 1]
        root["meshes"] = [["primitives": [["attributes": attributes, "indices": 2, "material": 0, "mode": 4]]]]
        root["images"] = [["bufferView": 4, "mimeType": textureMimeType]]
        root["textures"] = [["source": 0]]
        // The atlas already holds the photographed light, so viewers draw it unshaded; the
        // normals are exported for collision and hit testing.
        root["materials"] = [
            [
                "pbrMetallicRoughness": ["baseColorTexture": ["index": 0], "metallicFactor": 0, "roughnessFactor": 1],
                "doubleSided": true,
                "extensions": ["KHR_materials_unlit": [String: Any]()],
            ]
        ]
        root["nodes"] = [["mesh": 0]]
        root["scenes"] = [["nodes": [0]]]
        root["scene"] = 0
        root.removeValue(forKey: "extensionsRequired")
        if unlit {
            root["extensionsUsed"] = ["KHR_materials_unlit"]
        } else {
            root["materials"] = [
                [
                    "pbrMetallicRoughness": [
                        "baseColorTexture": ["index": 0], "metallicFactor": 0, "roughnessFactor": 1,
                    ],
                    "doubleSided": true,
                ]
            ]
        }
        var json = try JSONSerialization.data(withJSONObject: root, options: [.sortedKeys])
        while !json.count.isMultiple(of: 4) { json.append(32) }
        var output = Data()
        func append(_ word: UInt32) {
            var value = word.littleEndian
            withUnsafeBytes(of: &value) { output.append(contentsOf: $0) }
        }
        append(0x4654_6c67)
        append(2)
        append(UInt32(28 + json.count + binary.count))
        append(UInt32(json.count))
        append(0x4e4f_534a)
        output.append(json)
        append(UInt32(binary.count))
        append(0x004e_4942)
        output.append(binary)
        guard output.count <= 100 * 1024 * 1024 else {
            throw MobileError("Edited model exceeds the 100 MB mobile limit.")
        }
        return output
    }
}
