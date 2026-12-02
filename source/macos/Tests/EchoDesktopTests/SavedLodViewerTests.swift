import AppKit
import EchoRendering
import SwiftUI
import XCTest

@testable import EchoDesktop

final class SavedLodViewerTests: XCTestCase {
    @MainActor
    func testSavedLodLevelsAndBoundsInNativeViewer() async throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_TEST_LOD_PROJECT"], let runID = environment["ECHO_TEST_LOD_RUN"],
            let output = environment["ECHO_TEST_RENDER_DIR"]
        else { throw XCTSkip("Set a saved LOD project, run and render directory for visual inspection.") }
        let root = URL(fileURLWithPath: path)
        let stage: PipelineStage = environment["ECHO_TEST_LOD_STAGE"] == "texture" ? .texture : .export
        let run = try await SavedRunFixture.read(root, id: runID)
        let json = ArtifactJSONReader()
        let reader = SavedArtifactReader(
            scenes: NativeSceneFactory(), images: ArtifactImageRenderer(), glb: GlbAssetReader(),
            featureMatches: FeatureMatchIndexer(json: json),
            depths: SavedDepthArtifactReader(maps: DepthMapReader(), images: ArtifactImageRenderer(), json: json),
            fusion: SavedFusionArtifactReader(json: json, scenes: NativeSceneFactory()), json: json)
        let model = ArtifactViewModel(reader: reader)
        await model.configure(root: path, run: run, stage: stage)
        XCTAssertTrue(model.modes.contains("Scene graph"))
        let presentation = try await reader.load(
            root: root, run: run, stage: stage, unit: nil, mode: "Scene graph", slice: 0)
        let lod = try XCTUnwrap(presentation.lod)
        let controller = SceneViewportController()
        let host = NSHostingView(
            rootView: Artifact3DViewer(
                presentation: presentation, openFeatures: { _ in }, controller: controller,
                showGround: .constant(false)))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 1200, height: 800),
            styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        window.contentView = host
        window.orderFront(nil)
        defer {
            lod.stop()
            window.orderOut(nil)
        }
        let folder = URL(fileURLWithPath: output)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        host.layoutSubtreeIfNeeded()
        for level in 0...lod.manifest.root.maximumLevel {
            lod.level = level
            lod.showBounds = true
            lod.showAllBounds = level == 0
            for _ in 0..<600 {
                try await Task.sleep(for: .milliseconds(50))
                if let view = controller.view { lod.update(in: view) }
                if !lod.loading { break }
            }
            XCTAssertNil(lod.error)
            XCTAssertFalse(lod.loading)
            XCTAssertFalse(lod.activeTiles.isEmpty)
            let expected = TileSelection().select(
                root: lod.manifest.root, level: level, camera: .zero, pixelsPerUnit: 1,
                orthographic: true, targetPixels: 6, available: allTileIDs(lod.manifest.root))
            XCTAssertEqual(lod.activeTiles, expected.visible.map(\.id).sorted())
            XCTAssertEqual(lod.triangles, expected.visible.reduce(0) { $0 + $1.triangles })
            try await Task.sleep(for: .milliseconds(200))
            host.layoutSubtreeIfNeeded()
            let bitmap = try XCTUnwrap(host.bitmapImageRepForCachingDisplay(in: host.bounds))
            host.cacheDisplay(in: host.bounds, to: bitmap)
            try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(
                to: folder.appendingPathComponent("lod-level-\(level).png"))
            if let view = controller.view {
                let image = view.snapshot()
                let sceneBitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(image.tiffRepresentation)))
                try XCTUnwrap(sceneBitmap.representation(using: .png, properties: [:])).write(
                    to: folder.appendingPathComponent("lod-scene-\(level).png"))
            }
        }
        lod.level = -1
        lod.showAllBounds = false
        if let view = controller.view {
            lod.update(in: view)
            XCTAssertNotNil(view.pointOfView)
        }
    }

    private func allTileIDs(_ tile: TileNode) -> Set<String> {
        tile.children.reduce(into: Set([tile.id])) { $0.formUnion(allTileIDs($1)) }
    }
}
