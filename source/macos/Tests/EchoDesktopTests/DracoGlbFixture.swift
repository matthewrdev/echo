import EchoTestSupport
import Foundation
import XCTest

struct DracoGlbFixture {
    // A single triangle encoded by Echo's bundled Draco encoder (position ID 0, UV ID 1).
    private let payload =
        "RFJBQ08CAgEBAAAAAwEBAQAAAQf/AREBAQAC/wAAAAAAAQAJAwAAAgEDCQIAAQIBAQEAAwNVFa0qAwRwgTEQAAAAAP8/AAAAAAAAAAAAAAAAAAAAAIA/DgEBAQADA1UVrSoDBHCBGQIAAAAA/w8AAAAAAAAAAAAAAACAPww="

    func make(uvID: Int = 1, vertexCount: Int = 3, truncate: Bool = false, invalidRange: Bool = false) throws -> URL {
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let original = try Data(contentsOf: source)
        let jsonLength = original.withUnsafeBytes { Int($0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)) }
        var root = try XCTUnwrap(
            JSONSerialization.jsonObject(with: original.subdata(in: 20..<(20 + jsonLength))) as? [String: Any])
        var binary = original.subdata(in: (28 + jsonLength)..<original.count)
        let offset = binary.count
        var compressed = try XCTUnwrap(Data(base64Encoded: payload))
        if truncate { compressed = compressed.prefix(12) }
        binary.append(compressed)
        while !binary.count.isMultiple(of: 4) { binary.append(0) }
        var views = try XCTUnwrap(root["bufferViews"] as? [[String: Any]])
        let compressedView = views.count
        views.append([
            "buffer": 0, "byteOffset": invalidRange ? Int.max : offset, "byteLength": compressed.count,
        ])
        root["bufferViews"] = views
        root["buffers"] = [["byteLength": binary.count]]
        var accessors = try XCTUnwrap(root["accessors"] as? [[String: Any]])
        for index in accessors.indices {
            accessors[index].removeValue(forKey: "bufferView")
            accessors[index]["count"] = index == 2 ? 3 : vertexCount
        }
        accessors[2]["componentType"] = 5123
        root["accessors"] = accessors
        root["extensionsRequired"] = ["KHR_draco_mesh_compression"]
        root["extensionsUsed"] = ["KHR_draco_mesh_compression"]
        root["meshes"] = [
            [
                "primitives": [
                    [
                        "attributes": ["POSITION": 0, "TEXCOORD_0": 1], "indices": 2, "material": 1,
                        "extensions": [
                            "KHR_draco_mesh_compression": [
                                "bufferView": compressedView, "attributes": ["POSITION": 0, "TEXCOORD_0": uvID],
                            ]
                        ],
                    ]
                ]
            ]
        ]
        var json = try JSONSerialization.data(withJSONObject: root, options: [.sortedKeys])
        while !json.count.isMultiple(of: 4) { json.append(32) }
        var output = Data()
        for value: UInt32 in [0x4654_6c67, 2, UInt32(28 + json.count + binary.count), UInt32(json.count), 0x4e4f_534a] {
            append(value, to: &output)
        }
        output.append(json)
        append(UInt32(binary.count), to: &output)
        append(0x004e_4942, to: &output)
        output.append(binary)
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("echo-draco-\(UUID()).glb")
        try output.write(to: file)
        return file
    }

    private func append(_ value: UInt32, to data: inout Data) {
        var littleEndian = value.littleEndian
        withUnsafeBytes(of: &littleEndian) { data.append(contentsOf: $0) }
    }
}
