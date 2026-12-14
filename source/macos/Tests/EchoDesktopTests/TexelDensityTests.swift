import EchoDensity
import EchoRendering
import Metal
import SceneKit
import XCTest

@testable import EchoDesktop

final class TexelDensityTests: XCTestCase {
    func testAreaWeightedDensityWithMirroredUVsAndRectangularAtlas() throws {
        let surface = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 4]],
            faces: [[0, 1, 2], [0, 1, 3], [0, 0, 1]], sourceImages: [])
        let density = try XCTUnwrap(
            TexelDensity(
                surface: surface, uvs: [[0, 0.5], [1, 0.5], [0, 1], [0, 0]], width: 100, height: 200))
        XCTAssertEqual(density.perFace[0], 100)
        XCTAssertEqual(density.perFace[1], 50)
        XCTAssertTrue(density.perFace[2].isNaN)
        XCTAssertEqual(density.range, 50...100)
        XCTAssertEqual(density.average, sqrt(4000), accuracy: 0.00001)
        XCTAssertNil(TexelDensity(surface: surface, uvs: [], width: 100, height: 200))
    }

    func testAbsoluteHeatmapAndUnitConversions() {
        for (index, tick) in TexelDensityScale.absolute.ticks.enumerated() {
            XCTAssertEqual(TexelDensityScale.absolute.colour(tick), TexelDensityScale.colours[index])
        }
        XCTAssertEqual(TexelDensityScale.absolute.colour(0), TexelDensityScale.absolute.colour(1))
        XCTAssertEqual(TexelDensityScale.absolute.colour(5000), TexelDensityScale.absolute.colour(1000))
        XCTAssertEqual(TexelDensityUnit.metre.convert(50), 50)
        XCTAssertEqual(TexelDensityUnit.centimetre.convert(50), 0.5)
        XCTAssertEqual(TexelDensityUnit.squareCentimetre.convert(50), 0.25)
    }

    func testAutomaticScaleSpansFiniteExtremesAndHandlesUniformModels() {
        for range in [0.0...15, 8.0...15] {
            let scale = TexelDensityScale.automatic(range)
            XCTAssertEqual(scale.ticks.first, range.lowerBound)
            XCTAssertEqual(scale.ticks.last, range.upperBound)
            for (index, tick) in scale.ticks.enumerated() {
                let delta = scale.colour(tick) - TexelDensityScale.colours[index]
                XCTAssertLessThan(simd_length(delta), 0.00001)
            }
        }
        let uniform = TexelDensityScale.automatic(8...8)
        XCTAssertEqual(uniform.ticks, [8])
        XCTAssertEqual(uniform.colour(8), TexelDensityScale.colours[1])
    }

    @MainActor
    func testHoverPicksSameFaceInTextureAndHeatmap() async throws {
        guard MTLCreateSystemDefaultDevice() != nil else { throw XCTSkip("Metal required") }
        let surface = Surface(
            vertices: [[-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0]],
            faces: [[0, 1, 2], [0, 2, 3]], sourceImages: [])
        let uvs: [[Double]] = [[0, 0], [1, 0], [1, 1], [0.5, 1]]
        let density = try XCTUnwrap(TexelDensity(surface: surface, uvs: uvs, width: 100, height: 100))
        let view = ArtifactSceneView(frame: CGRect(x: 0, y: 0, width: 200, height: 200))
        let hover = TexelDensityHover()
        for mode in [MeshViewMode.textured, .density] {
            let scene = NativeSceneFactory().make(
                reconstruction: nil, points: [], photos: [], root: FileManager.default.temporaryDirectory,
                surface: surface, uvs: uvs, meshMode: mode, density: density)
            let camera = try XCTUnwrap(scene.rootNode.childNode(withName: "viewer-camera", recursively: false))
            camera.position = SCNVector3(0, 0, 4)
            camera.eulerAngles = SCNVector3Zero
            camera.camera?.usesOrthographicProjection = true
            camera.camera?.orthographicScale = 2
            view.needsInitialFit = false
            view.scene = scene
            view.pointOfView = camera
            hover.inspect(in: view, at: CGPoint(x: 125, y: 75))
            XCTAssertEqual(hover.face, 0)
            hover.inspect(in: view, at: CGPoint(x: 75, y: 125))
            XCTAssertEqual(hover.face, 1)
            hover.inspect(in: view, at: CGPoint(x: 5, y: 5))
            XCTAssertNil(hover.face)
            if mode == .density {
                let node = try XCTUnwrap(scene.rootNode.childNode(withName: "artifact", recursively: false))
                let original = try XCTUnwrap(node.geometry?.sources(for: .color).first?.data)
                try await TexelDensityRecolour.apply(.automatic(density.range), density: density, to: node)
                XCTAssertNotEqual(node.geometry?.sources(for: .color).first?.data, original)
                XCTAssertTrue(view.pointOfView === camera)
                hover.inspect(in: view, at: CGPoint(x: 75, y: 125))
                XCTAssertEqual(hover.face, 1)
                try await TexelDensityRecolour.apply(.absolute, density: density, to: node)
                XCTAssertEqual(node.geometry?.sources(for: .color).first?.data, original)
            }
        }
    }
}
