import EchoMobile
import SceneKit
import XCTest

@testable import EchoMobileApp

@MainActor
final class ReviewDensityTests: XCTestCase {
    func testHeatmapPreservesPickingAndRestoresOriginalGeometry() async throws {
        let positions: [Float] = [-1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0]
        let coordinates: [Float] = [0, 0, 1, 0, 1, 1, 0.75, 1]
        let indices: [UInt32] = [0, 1, 2, 0, 2, 3]
        let density = try XCTUnwrap(
            ReviewDensity(
                positions: positions.withUnsafeBytes { Data($0) }, indices: indices.withUnsafeBytes { Data($0) },
                coordinates: coordinates.withUnsafeBytes { Data($0) }, width: 200, height: 200, metric: true))
        XCTAssertEqual(density.values.perFace, [100, 50])
        let original = try await density.geometry(scale: .absolute)
        let heatmap = try await density.geometry(scale: .automatic(density.values.range))
        let view = SCNView(frame: CGRect(x: 0, y: 0, width: 200, height: 200))
        let scene = ReviewScene()
        scene.density = density
        let model = SCNNode(geometry: original)
        model.name = "review-artifact"
        scene.rootNode.addChildNode(model)
        let camera = SCNNode()
        camera.name = "review-camera"
        camera.camera = SCNCamera()
        camera.position = SCNVector3(0, 0, 4)
        scene.rootNode.addChildNode(camera)
        let controller = ReviewSceneController(onSelect: { _ in })
        controller.attach(view)
        controller.display(scene, angle: .perspective, zoom: 0, reset: 0)
        camera.camera?.usesOrthographicProjection = true
        camera.camera?.orthographicScale = 2
        var face: Int?
        controller.onFace = { face = $0 }
        controller.apply(ReviewDisplayOptions(mode: .density), heatmap: heatmap)
        XCTAssertTrue(model.geometry === heatmap)
        controller.inspect(at: CGPoint(x: 125, y: 125))
        XCTAssertEqual(face, 0)
        controller.inspect(at: CGPoint(x: 75, y: 75))
        XCTAssertEqual(face, 1)
        controller.inspect(at: CGPoint(x: 5, y: 5))
        XCTAssertNil(face)
        controller.apply(ReviewDisplayOptions())
        XCTAssertTrue(model.geometry === original)
    }

    func testSavedMobileDensityRender() async throws {
        guard let path = ProcessInfo.processInfo.environment["ECHO_TEST_COMPLETED_GLB"] else {
            throw XCTSkip("Set ECHO_TEST_COMPLETED_GLB to a mobile-compatible saved model.")
        }
        let mesh = try MobileMeshReader().read(URL(fileURLWithPath: path))
        let density = try XCTUnwrap(ReviewDensity(mesh: mesh, metric: true))
        let geometry = try await density.geometry(scale: .automatic(density.values.range))
        XCTAssertEqual(geometry.elements.first?.primitiveCount, mesh.triangleCount)
        let scene = SCNScene()
        let model = SCNNode(geometry: geometry)
        scene.rootNode.addChildNode(model)
        let bounds = model.boundingSphere
        let camera = SCNNode()
        camera.camera = SCNCamera()
        camera.camera?.usesOrthographicProjection = true
        camera.camera?.orthographicScale = Double(bounds.radius)
        camera.camera?.zFar = 6 * Double(bounds.radius)
        camera.position = bounds.center
        camera.position.z += 3 * bounds.radius
        scene.rootNode.addChildNode(camera)
        let renderer = SCNRenderer(device: MTLCreateSystemDefaultDevice(), options: nil)
        renderer.scene = scene
        renderer.pointOfView = camera
        let image = renderer.snapshot(atTime: 0, with: CGSize(width: 640, height: 640), antialiasingMode: .none)
        let bitmap = try XCTUnwrap(image.cgImage)
        let context = try XCTUnwrap(
            CGContext(
                data: nil, width: 128, height: 128, bitsPerComponent: 8,
                bytesPerRow: 512, space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
        context.draw(bitmap, in: CGRect(x: 0, y: 0, width: 128, height: 128))
        let bytes = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
        let hasColour = stride(from: 0, to: 128 * 512, by: 4).contains { i in
            let r = Int(bytes[i])
            let g = Int(bytes[i + 1])
            let b = Int(bytes[i + 2])
            return max(r, g, b) - min(r, g, b) > 30
        }
        XCTAssertTrue(hasColour, "Density colours must survive SceneKit rendering")
        let attachment = XCTAttachment(image: image)
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
