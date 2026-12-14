import AppKit
import EchoMobile
import EchoRendering
import SceneKit
import XCTest

@testable import EchoDesktop

@MainActor
final class SurfaceDistanceTests: XCTestCase {
    func testDistanceAndRestartOnTransformedMesh() throws {
        let surface = Surface(
            vertices: [[-2, -2, 0], [2, -2, 0], [2, 2, 0], [-2, 2, 0]], faces: [[0, 1, 2], [0, 2, 3]], sourceImages: [])
        let view = ArtifactSceneView(frame: CGRect(x: 0, y: 0, width: 800, height: 600))
        let scene = NativeSceneFactory().make(
            reconstruction: nil, points: [], photos: [], root: FileManager.default.temporaryDirectory, surface: surface)
        view.scene = scene
        view.pointOfView = scene.rootNode.childNode(withName: "viewer-camera", recursively: false)
        view.fitArtifact(direction: .north)
        let model = try XCTUnwrap(scene.rootNode.childNode(withName: "artifact", recursively: false))
        model.simdScale = SIMD3(repeating: 2)
        let measurement = SurfaceDistance()
        func select(_ x: CGFloat, _ y: CGFloat, start: Bool) -> Bool {
            let screen = view.projectPoint(SCNVector3(x, y, 0))
            return measurement.pick(
                at: CGPoint(x: screen.x, y: screen.y), in: view, artifactName: "artifact", starting: start,
                backFaces: true)
        }
        XCTAssertTrue(select(-0.75, -1, start: true))
        XCTAssertTrue(measurement.awaitingEnd)
        XCTAssertFalse(select(20, 20, start: false))
        XCTAssertTrue(select(0.75, 1, start: false))
        XCTAssertEqual(try XCTUnwrap(measurement.distance), 2.5, accuracy: 0.001)
        XCTAssertTrue(select(0, 0, start: true))
        XCTAssertNil(measurement.distance)
        measurement.clear()
        XCTAssertNil(scene.rootNode.childNode(withName: "surface-distance", recursively: false))
        model.isHidden = true
        XCTAssertFalse(select(0, 0, start: true))
    }

    func testHoldAndClickOnSavedGLB() async throws {
        guard let path = ProcessInfo.processInfo.environment["ECHO_TEST_COMPLETED_GLB"] else {
            throw XCTSkip("Set ECHO_TEST_COMPLETED_GLB to inspect a saved model.")
        }
        let file = URL(fileURLWithPath: path)
        let document = try await StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()).open(file)
        let view = ArtifactSceneView(frame: CGRect(x: 0, y: 0, width: 800, height: 600))
        let window = NSWindow(contentRect: view.bounds, styleMask: .titled, backing: .buffered, defer: false)
        window.contentView = view
        window.makeKeyAndOrderFront(nil)
        defer { window.orderOut(nil) }
        let measurement = SurfaceDistance()
        view.measurement = measurement
        view.scene = try XCTUnwrap(document.presentation?.scene)
        view.pointOfView = view.scene?.rootNode.childNode(withName: "viewer-camera", recursively: false)
        view.fitArtifact()
        func event(_ type: NSEvent.EventType, _ x: CGFloat) throws -> NSEvent {
            try XCTUnwrap(
                NSEvent.mouseEvent(
                    with: type, location: CGPoint(x: x, y: 300), modifierFlags: [], timestamp: 0,
                    windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1))
        }
        view.mouseDown(with: try event(.leftMouseDown, 400))
        try await Task.sleep(for: .milliseconds(900))
        view.mouseUp(with: try event(.leftMouseUp, 400))
        XCTAssertTrue(measurement.awaitingEnd)
        view.mouseDown(with: try event(.leftMouseDown, 500))
        view.mouseUp(with: try event(.leftMouseUp, 500))
        XCTAssertGreaterThan(try XCTUnwrap(measurement.distance), 0)
        if let output = ProcessInfo.processInfo.environment["ECHO_TEST_RENDER_DIR"] {
            let bitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(view.snapshot().tiffRepresentation)))
            try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(
                to: URL(fileURLWithPath: output).appendingPathComponent("measured.png"))
        }
    }
}
