import EchoTestSupport
import EchoRendering
import SceneKit
import XCTest

@testable import EchoDesktop

final class TileTests: XCTestCase {
    func testManualLevelsAndIncompleteLoadsNeverMixParentsWithTheirChildren() {
        let root = hierarchy()
        let waiting = cut(root, level: 1, available: ["root", "root-0"])
        XCTAssertEqual(waiting.visible.map(\.id), ["root"])
        XCTAssertEqual(waiting.requested.map(\.id), ["root-1"])
        XCTAssertTrue(waiting.retained.contains("root-0"))
        let ready = cut(root, level: 1, available: ["root", "root-0", "root-1", "root-0-0"])
        XCTAssertEqual(ready.visible.map(\.id), ["root-0", "root-1"])
        let detail = cut(root, level: 2, available: ["root", "root-0", "root-1", "root-0-0"])
        XCTAssertEqual(detail.visible.map(\.id), ["root-0-0", "root-1"])
        XCTAssertEqual(cut(root, level: 0, available: ["root"]).visible.map(\.id), ["root"])
    }

    func testAutomaticSelectionRespondsToDistanceAndOrthographicScale() {
        let root = hierarchy()
        let available: Set<String> = ["root", "root-0", "root-1", "root-0-0"]
        let selection = TileSelection()
        let distant = selection.select(
            root: root, level: -1, camera: SIMD3(0, 0, 1000), pixelsPerUnit: 300,
            orthographic: false, targetPixels: 6, available: available)
        XCTAssertEqual(distant.visible.map(\.id), ["root"])
        let close = selection.select(
            root: root, level: -1, camera: SIMD3(0, 0, 3), pixelsPerUnit: 300,
            orthographic: false, targetPixels: 6, available: available)
        XCTAssertEqual(close.visible.map(\.id), ["root-0-0", "root-1"])
        for distance in [3.0, 1000.0] {
            let ortho = selection.select(
                root: root, level: -1, camera: SIMD3(0, 0, distance), pixelsPerUnit: 1,
                orthographic: true, targetPixels: 6, available: available)
            XCTAssertEqual(ortho.visible.map(\.id), ["root"])
        }
    }

    func testManifestRejectsInvalidBoundsAndPaths() throws {
        try TileManifest(version: 1, root: hierarchy()).validate()
        for tile in [
            TileNode(
                id: "root", uri: "../root.glb", bounds: [[0, 0, 0], [1, 1, 1]], error: 0, triangles: 1, children: []),
            TileNode(id: "root", uri: "root.glb", bounds: [[0], [1]], error: 0, triangles: 1, children: []),
            TileNode(
                id: "root", uri: "root.glb", bounds: [[2, 0, 0], [1, 1, 1]], error: 0, triangles: 1, children: []),
        ] {
            XCTAssertThrowsError(try TileManifest(version: 1, root: tile).validate())
        }
    }

    @MainActor
    func testSceneStreamsSavedTilesAndDisplaysActiveOrEntireHierarchyBounds() async throws {
        let file = try GlbAssetFixture().make(textureSource: 1)
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer {
            try? FileManager.default.removeItem(at: file)
            try? FileManager.default.removeItem(at: directory)
        }
        for id in ["root", "root-0", "root-1", "root-0-0"] {
            try FileManager.default.copyItem(at: file, to: directory.appendingPathComponent(id + ".glb"))
        }
        let asset = try GlbAssetReader().read(file)
        let scene = NativeSceneFactory().make(
            reconstruction: nil, points: [], photos: [], root: directory,
            surface: asset.surface, uvs: asset.uvs, texture: asset.image)
        let lod = TileScene(
            manifest: TileManifest(version: 1, root: hierarchy()), scene: scene
        ) { tile in
            let asset = try GlbAssetReader().read(directory.appendingPathComponent(tile.uri))
            return SurfaceGeometryBuilder().make(
                surface: asset.surface, uvs: asset.uvs, texture: asset.image, mode: .textured)
        }
        defer { lod.stop() }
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
        XCTAssertEqual(lod.triangles, 20)
        let boxes = scene.rootNode.childNodes.filter { $0.name?.hasPrefix("lod-bounds-") == true }
        XCTAssertEqual(boxes.filter { !$0.isHidden }.count, 2)
        lod.showAllBounds = true
        lod.update(in: view)
        XCTAssertEqual(boxes.filter { !$0.isHidden }.count, 4)
        lod.level = 0
        lod.showBounds = false
        lod.update(in: view)
        XCTAssertEqual(lod.activeTiles, ["root"])
        XCTAssertTrue(boxes.allSatisfy(\.isHidden))
        XCTAssertEqual(scene.rootNode.childNode(withName: "artifact", recursively: false)?.childNodes.count, 1)
        try FileManager.default.removeItem(at: directory.appendingPathComponent("root-1.glb"))
        lod.level = 1
        for _ in 0..<200 {
            lod.update(in: view)
            if lod.error != nil { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertNotNil(lod.error)
        XCTAssertEqual(lod.activeTiles, ["root"])
    }

    private func cut(_ root: TileNode, level: Int, available: Set<String>) -> TileCut {
        TileSelection().select(
            root: root, level: level, camera: SIMD3(0, 0, 20), pixelsPerUnit: 300,
            orthographic: false, targetPixels: 6, available: available)
    }

    private func hierarchy() -> TileNode {
        func tile(_ id: String, children: [TileNode] = []) -> TileNode {
            TileNode(
                id: id, uri: id + ".glb", bounds: [[-1, -1, -1], [1, 1, 1]], error: children.isEmpty ? 0 : 1,
                triangles: 10, children: children)
        }
        return tile("root", children: [tile("root-0", children: [tile("root-0-0")]), tile("root-1")])
    }
}
