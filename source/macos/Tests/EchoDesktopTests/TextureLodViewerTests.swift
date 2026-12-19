import AppKit
import EchoRendering
import EchoTestSupport
import SceneKit
import XCTest

@testable import EchoDesktop

final class TextureLodViewerTests: XCTestCase {
    @MainActor
    func testTextureStreamsItsOwnTilesWithoutAnExportAndRetainsParentOnMissingTile() async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let fixture = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: fixture) }
        let asset = try GlbAssetReader().read(fixture)
        let textureFolder = directory.appendingPathComponent("texture")
        for id in ["root", "root-0", "root-1"] {
            let folder = id == "root" ? textureFolder : textureFolder.appendingPathComponent("tiles/" + id)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try write(
                [
                    "vertices": asset.surface.vertices, "faces": asset.surface.faces, "sourceImages": [],
                ], to: folder.appendingPathComponent("mesh.json"))
            try write(
                [
                    "uvs": asset.uvs, "meshFile": "mesh.json", "size": 1,
                ], to: folder.appendingPathComponent("texture.json"))
            let bitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(asset.image.tiffRepresentation)))
            try XCTUnwrap(bitmap.representation(using: .jpeg, properties: [:])).write(
                to: folder.appendingPathComponent("atlas.jpg"))
        }
        let children = [tile("root-0"), tile("root-1")]
        try write(
            ["version": 1, "root": tile("root", children: children)],
            to: textureFolder.appendingPathComponent("tiles.json"))
        let run: RunData = try JSONDecoder().decode(
            RunData.self,
            from: JSONSerialization.data(withJSONObject: [
                "id": "texture-only", "status": "completed", "target": "texture", "artifacts": ["texture": "texture"],
                "snapshot": [
                    "id": "test", "name": "Test", "revision": 1, "images": [], "settings": [:], "hints": [],
                    "catalog": ProjectFixture.catalog,
                ],
            ]))
        let json = ArtifactJSONReader()
        let reader = SavedArtifactReader(
            scenes: NativeSceneFactory(), images: ArtifactImageRenderer(), glb: GlbAssetReader(),
            featureMatches: FeatureMatchIndexer(json: json),
            depths: SavedDepthArtifactReader(maps: DepthMapReader(), images: ArtifactImageRenderer(), json: json),
            fusion: SavedFusionArtifactReader(json: json, scenes: NativeSceneFactory()), json: json)
        let model = ArtifactViewModel(reader: reader)
        await model.configure(root: directory.path, run: run, stage: .texture)
        XCTAssertTrue(model.modes.contains("Scene graph"))
        let presentation = try await reader.load(
            root: directory, run: run, stage: .texture, unit: nil, mode: "Scene graph", slice: 0)
        let lod = try XCTUnwrap(presentation.lod)
        defer { lod.stop() }
        let scene = try XCTUnwrap(presentation.scene)
        let view = SCNView(frame: NSRect(x: 0, y: 0, width: 640, height: 480))
        view.scene = scene
        view.pointOfView = scene.rootNode.childNode(withName: "viewer-camera", recursively: false)
        lod.level = 1
        lod.showBounds = true
        for _ in 0..<200 {
            lod.update(in: view)
            if lod.activeTiles == ["root-0", "root-1"] { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertNil(lod.error)
        XCTAssertEqual(lod.activeTiles, ["root-0", "root-1"])
        XCTAssertEqual(lod.triangles, 2)
        XCTAssertEqual(
            scene.rootNode.childNodes.filter { $0.name?.hasPrefix("lod-bounds-") == true && !$0.isHidden }.count, 2)
        lod.level = 0
        lod.update(in: view)
        try FileManager.default.removeItem(at: textureFolder.appendingPathComponent("tiles/root-1/atlas.jpg"))
        lod.level = 1
        for _ in 0..<200 {
            lod.update(in: view)
            if lod.error != nil { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertNotNil(lod.error)
        XCTAssertEqual(lod.activeTiles, ["root"])
        try FileManager.default.removeItem(at: textureFolder.appendingPathComponent("tiles.json"))
        XCTAssertFalse(model.modes.contains("Scene graph"))
    }

    func testActivityCanFollowProcessingWithoutChangingTheSelectedViewer() throws {
        let progress = try JSONDecoder().decode(
            RunProgress.self, from: Data(#"{"stage":"texture","message":"Packing"}"#.utf8))
        XCTAssertEqual(ActivityLogScope.running.stage(selected: .mesh, running: progress), .texture)
        XCTAssertEqual(ActivityLogScope.stage.stage(selected: .mesh, running: progress), .mesh)
        XCTAssertEqual(ActivityLogScope.running.stage(selected: .mesh, running: nil), .mesh)
    }

    private func tile(_ id: String, children: [[String: Any]] = []) -> [String: Any] {
        [
            "id": id, "uri": id + ".glb", "bounds": [[0, 0, 0], [1, 1, 1]], "error": children.isEmpty ? 0 : 1,
            "triangles": 1, "children": children,
        ]
    }

    private func write(_ value: [String: Any], to file: URL) throws {
        try BinaryArtifactFixture.write(file, value: value)
    }
}
