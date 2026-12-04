import AppKit
import EchoRendering
import XCTest

@testable import EchoDesktop

final class DracoViewingTests: XCTestCase {
    func testCompressedOnlyMeshRetainsGeometryUVsAndColourTexture() async throws {
        let file = try DracoGlbFixture().make()
        defer { try? FileManager.default.removeItem(at: file) }
        let asset = try GlbAssetReader().read(file)
        XCTAssertEqual(asset.surface.faces.count, 1)
        XCTAssertEqual(asset.surface.vertices.count, 3)
        let expected = [[0.0, 0, 0], [1, 0, 0], [0, 1, 0]]
        for index in asset.surface.vertices.indices {
            let point = asset.surface.vertices[index]
            XCTAssertTrue(expected.contains(point))
            XCTAssertEqual(asset.uvs[index][0], point[0], accuracy: 0.0001)
            XCTAssertEqual(asset.uvs[index][1], point[1], accuracy: 0.0001)
        }
        let bitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(asset.image.tiffRepresentation)))
        let colour = try XCTUnwrap(bitmap.colorAt(x: 0, y: 0)?.usingColorSpace(.deviceRGB))
        XCTAssertGreaterThan(colour.redComponent, 0.9)
        XCTAssertGreaterThan(colour.greenComponent, 0.9)
        XCTAssertLessThan(colour.blueComponent, 0.1)
        let presentation = try await StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()).load(
            file)
        XCTAssertNotNil(presentation.scene?.rootNode.childNode(withName: "artifact", recursively: false))
    }

    func testMalformedDracoFailsWithoutUsingStaleUncompressedBuffers() throws {
        let files = try [
            DracoGlbFixture().make(uvID: 99), DracoGlbFixture().make(vertexCount: 4),
            DracoGlbFixture().make(truncate: true), DracoGlbFixture().make(invalidRange: true),
        ]
        defer { for file in files { try? FileManager.default.removeItem(at: file) } }
        for file in files {
            XCTAssertThrowsError(try GlbAssetReader().read(file)) { error in
                XCTAssertTrue(error is ModelRenderError)
            }
        }
    }
}
