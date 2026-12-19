import AppKit
import EchoRendering
import EchoTestSupport
import XCTest

@testable import EchoDesktop

final class StandaloneModelTests: XCTestCase {
    func testOpensTexturedGLBWithoutAProject() async throws {
        let file = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: file) }
        let reader = StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory())

        let presentation = try await reader.load(file)

        let scene = try XCTUnwrap(presentation.scene)
        let mesh = try XCTUnwrap(scene.rootNode.childNode(withName: "artifact", recursively: false)?.geometry)
        XCTAssertEqual(mesh.elements.first?.primitiveCount, 1)
        let image = try XCTUnwrap(mesh.firstMaterial?.diffuse.contents as? NSImage)
        let bitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(image.tiffRepresentation)))
        let colour = try XCTUnwrap(bitmap.colorAt(x: 0, y: 0)?.usingColorSpace(.deviceRGB))
        XCTAssertGreaterThan(colour.redComponent, 0.9)
        XCTAssertGreaterThan(colour.greenComponent, 0.9)
        XCTAssertLessThan(colour.blueComponent, 0.1)
        XCTAssertNotNil(scene.rootNode.childNode(withName: "viewer-camera", recursively: false)?.camera)
        XCTAssertFalse(presentation.metricScale)
    }

    func testInvalidGLBReportsAnError() async throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("invalid-\(UUID()).glb")
        try Data("Not a GLB".utf8).write(to: file)
        defer { try? FileManager.default.removeItem(at: file) }
        let reader = StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory())

        do {
            _ = try await reader.load(file)
            XCTFail("An invalid model must not produce a viewer scene.")
        } catch {
            XCTAssertTrue(error is ModelRenderError)
            XCTAssertFalse(error.localizedDescription.isEmpty)
        }
    }
}
