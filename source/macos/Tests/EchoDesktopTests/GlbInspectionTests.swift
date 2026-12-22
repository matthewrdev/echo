import AppKit
import EchoRendering
import EchoTestSupport
import SceneKit
import XCTest

@testable import EchoDesktop

final class GlbInspectionTests: XCTestCase {
    func testInformationFollowsImageSourcesAndReportsEveryPrimitive() throws {
        let original = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: original) }
        let file = try rewrite(original) { root in
            root["asset"] = ["version": "2.0", "generator": "Inspection fixture"]
            root["extensionsUsed"] = ["KHR_draco_mesh_compression"]
            root["meshes"] = [
                [
                    "name": "Two primitives",
                    "primitives": [
                        ["attributes": ["POSITION": 0, "TEXCOORD_0": 1], "indices": 2, "material": 1],
                        ["attributes": ["POSITION": 0], "mode": 0],
                    ],
                ]
            ]
            root["nodes"] = [["mesh": 0], ["mesh": 0]]
            root["scenes"] = [["nodes": [0, 1]]]
            root["scene"] = 0
        }
        defer { try? FileManager.default.removeItem(at: file) }
        let information = try GlbAssetReader().inspect(file)
        let overview = try XCTUnwrap(information.sections.first?.entries.first)
        XCTAssertEqual(value("Generator", in: overview), "Inspection fixture")
        XCTAssertEqual(value("Meshes / primitives", in: overview), "1 / 2")
        let meshes = try XCTUnwrap(information.sections.first { $0.title == "Meshes" })
        XCTAssertEqual(meshes.entries.count, 2)
        XCTAssertEqual(value("Triangles", in: meshes.entries[0]), "1")
        XCTAssertEqual(value("Node instances", in: meshes.entries[0]), "2")
        XCTAssertEqual(value("Topology", in: meshes.entries[1]), "Points")
        XCTAssertEqual(value("Triangles", in: meshes.entries[1]), "0")
        let images = try XCTUnwrap(information.sections.first { $0.title == "Texture images" })
        XCTAssertEqual(value("Texture indices", in: images.entries[0]), "0, 1")
        XCTAssertEqual(value("Texture indices", in: images.entries[1]), "2")
        XCTAssertEqual(value("Dimensions", in: images.entries[1]), "1 × 1 px")
        XCTAssertNotNil(information.previewNotice)
        XCTAssertNotNil(try JSONSerialization.jsonObject(with: Data(information.json.utf8)) as? [String: Any])
    }

    func testUnsupportedMeshStillOpensInformation() async throws {
        let original = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: original) }
        let file = try rewrite(original) { $0["meshes"] = [] }
        defer { try? FileManager.default.removeItem(at: file) }
        let document = try await StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()).open(file)
        XCTAssertNil(document.presentation)
        XCTAssertNil(document.asset)
        XCTAssertNotNil(document.previewError)
        XCTAssertEqual(document.information.sections.first?.title, "Overview")
    }

    func testOpenDocumentSupportsAllMeshModesAndAtlas() async throws {
        let file = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: file) }
        let document = try await StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()).open(file)
        let asset = try XCTUnwrap(document.asset)
        XCTAssertNotNil(document.presentation?.scene)
        XCTAssertNil(document.previewError)
        for mode in MeshViewMode.allCases {
            let preview = try await StandaloneModelPreview(asset, mode: mode)
            let geometry = preview.geometry
            XCTAssertEqual(preview.holes != nil, mode == .holes)
            XCTAssertEqual(geometry.elements.first?.primitiveCount, 1)
            XCTAssertEqual(geometry.firstMaterial?.fillMode, mode == .wireframe ? .lines : .fill)
            XCTAssertEqual(
                geometry.sources(for: .color).isEmpty, ![.normals, .density, .inclination, .holes].contains(mode))
        }
        let atlas = try await StandaloneModelPreview.atlas(asset)
        XCTAssertEqual(atlas.triangles.count, 1)
        XCTAssertNil(atlas.coverage.statistics.gutterPixels, "GLB does not declare padding")
    }

    func testJsonOnlyGLBAndTruncatedChunks() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("inspection-\(UUID()).glb")
        defer { try? FileManager.default.removeItem(at: file) }
        var json = Data(#"{"asset":{"version":"2.0"},"scenes":[{}]}"#.utf8)
        while !json.count.isMultiple(of: 4) { json.append(32) }
        var data = words([0x4654_6c67, 2, UInt32(20 + json.count), UInt32(json.count), 0x4e4f_534a])
        data.append(json)
        try data.write(to: file)
        XCTAssertEqual(try GlbAssetReader().inspect(file).sections[1].entries.count, 1)
        data.removeLast()
        try data.write(to: file)
        XCTAssertThrowsError(try GlbAssetReader().inspect(file))
        data = words([0x4654_6c67, 2, 20, UInt32.max, 0x4e4f_534a])
        try data.write(to: file)
        XCTAssertThrowsError(try GlbAssetReader().inspect(file))
    }

    private func value(_ label: String, in entry: GlbInformationEntry) -> String? {
        entry.fields.first { $0.label == label }?.value
    }

    private func rewrite(_ file: URL, change: (inout [String: Any]) -> Void) throws -> URL {
        let data = try Data(contentsOf: file)
        let length = data.withUnsafeBytes { Int($0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)) }
        var root = try XCTUnwrap(
            JSONSerialization.jsonObject(with: data.subdata(in: 20..<(20 + length))) as? [String: Any])
        change(&root)
        var json = try JSONSerialization.data(withJSONObject: root)
        while !json.count.isMultiple(of: 4) { json.append(32) }
        let tail = data.subdata(in: (20 + length)..<data.count)
        var result = words([0x4654_6c67, 2, UInt32(20 + json.count + tail.count), UInt32(json.count), 0x4e4f_534a])
        result.append(json)
        result.append(tail)
        let output = FileManager.default.temporaryDirectory.appendingPathComponent("inspection-\(UUID()).glb")
        try result.write(to: output)
        return output
    }

    private func words(_ values: [UInt32]) -> Data {
        var data = Data()
        for value in values {
            var little = value.littleEndian
            withUnsafeBytes(of: &little) { data.append(contentsOf: $0) }
        }
        return data
    }
}
