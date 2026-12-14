import AppKit
import SceneKit
import XCTest

@testable import EchoDesktop

final class RestorationCameraSelectionTests: XCTestCase {
    @MainActor
    func testAutomaticSelectionNavigationAndStrokeKeepsItsSource() throws {
        let model = TextureRestorationEditorModel()
        model.load(nil, alignment: "alignment")
        model.updateCameras(["first", "second", "third"])
        XCTAssertEqual(model.sourceImageId, "first")
        XCTAssertNotNil(model.brush)
        let view = ArtifactSceneView(frame: .zero)
        view.restorationModel = model
        XCTAssertTrue(view.handleCameraKey(try key(124)))
        XCTAssertEqual(model.sourceImageId, "second")
        model.updateCameras(["first", "second"])
        XCTAssertEqual(model.sourceImageId, "second", "Moving over the surface keeps a source that still sees it")
        XCTAssertTrue(view.handleCameraKey(try key(124)))
        XCTAssertEqual(model.sourceImageId, "second", "Navigation stops at the last visible camera")
        model.beginStroke()
        model.updateCameras(["third"])
        XCTAssertTrue(view.handleCameraKey(try key(123)))
        XCTAssertEqual(model.sourceImageId, "second", "A stroke must never change source midway through painting")
        model.append(
            TexturePriorityStroke(
                weight: 4,
                samples: [
                    TextureBrushSample(centre: [0, 0, 4], normal: [0, 0, -1], radius: 1, depth: 0.25)
                ]))
        model.endStroke()
        XCTAssertEqual(model.painting.strokes.last?.sourceImageId, "second")
        model.updateCameras(["third"])
        XCTAssertEqual(model.sourceImageId, "third")
        model.updateCameras([])
        XCTAssertTrue(model.sourceImageId.isEmpty)
        XCTAssertNil(model.brush)
        model.moveCamera(by: 1)
        XCTAssertTrue(model.sourceImageId.isEmpty)
    }

    @MainActor
    func testCamerasMustSeeTargetInsideImageWithoutOccludingGeometry() throws {
        let data = try inspection()
        let artifact = SCNNode(geometry: SCNPlane(width: 20, height: 20))
        artifact.position = SCNVector3(0, 0, 4)
        let scene = SCNScene()
        scene.rootNode.addChildNode(artifact)
        let view = SCNView(frame: NSRect(x: 0, y: 0, width: 100, height: 100))
        view.scene = scene
        _ = view.snapshot()
        let visibility = RestorationCameraVisibility()
        XCTAssertEqual(
            visibility.cameras(at: SCNVector3(0, 0, 4), data: data, artifact: artifact), ["front", "side"])
        let blocker = SCNNode(geometry: SCNBox(width: 0.5, height: 0.5, length: 0.5, chamferRadius: 0))
        blocker.position = SCNVector3(0, 0, -2)
        artifact.addChildNode(blocker)
        _ = view.snapshot()
        XCTAssertEqual(
            visibility.cameras(at: SCNVector3(0, 0, 4), data: data, artifact: artifact), ["side"],
            "A camera whose ray crosses foreground geometry cannot restore this part")
        let cloud = SCNNode(
            geometry: SCNGeometry(
                sources: [SCNGeometrySource(vertices: [SCNVector3(0, 0, 4)])],
                elements: [SCNGeometryElement(indices: [Int32(0)], primitiveType: .point)]))
        XCTAssertTrue(
            visibility.cameras(at: SCNVector3(0, 0, 4), data: data, artifact: cloud).isEmpty,
            "Restoration requires a surface to establish visibility")
    }

    @MainActor
    func testViewportChoosesCameraAtSurfaceWithoutPicker() throws {
        let view = ArtifactSceneView(frame: NSRect(x: 0, y: 0, width: 800, height: 600))
        let scene = SCNScene()
        let artifact = SCNNode(geometry: SCNPlane(width: 6, height: 6))
        artifact.name = "artifact"
        scene.rootNode.addChildNode(artifact)
        let camera = SCNNode()
        camera.camera = SCNCamera()
        camera.position = SCNVector3(0, 0, 10)
        scene.rootNode.addChildNode(camera)
        view.scene = scene
        view.pointOfView = camera
        view.cameraInspection = try inspection()
        artifact.position.z = 4
        view.needsInitialFit = false
        _ = view.snapshot()
        let model = TextureRestorationEditorModel()
        model.load(nil, alignment: "alignment")
        view.restorationModel = model
        view.updateRestorationCameras(at: NSPoint(x: 400, y: 300))
        XCTAssertEqual(model.visibleCameraIDs, ["front", "side"])
        XCTAssertEqual(model.sourceImageId, "front")
        XCTAssertTrue(view.handleCameraKey(try key(124)))
        XCTAssertEqual(model.sourceImageId, "side")
    }

    @MainActor
    func testStrokeRejectsOutOfFrameAndOccludedSurfaceWithoutChangingCamera() throws {
        let view = ArtifactSceneView(frame: NSRect(x: 0, y: 0, width: 800, height: 600))
        let scene = SCNScene()
        let artifact = SCNNode(geometry: SCNPlane(width: 20, height: 20))
        artifact.name = "artifact"
        artifact.position.z = 4
        scene.rootNode.addChildNode(artifact)
        let camera = SCNNode()
        camera.camera = SCNCamera()
        camera.position = SCNVector3(0, 0, 10)
        scene.rootNode.addChildNode(camera)
        view.scene = scene
        view.pointOfView = camera
        view.cameraInspection = try inspection()
        view.needsInitialFit = false
        _ = view.snapshot()
        let model = TextureRestorationEditorModel()
        model.load(nil, alignment: "alignment")
        view.restorationModel = model
        view.textureBrush.finished = model.append
        let centre = view.projectPoint(SCNVector3(0, 0, 4))
        let outside = view.projectPoint(SCNVector3(0, 3.15, 4))
        view.mouseDown(with: try mouse(.leftMouseDown, at: centre))
        XCTAssertTrue(model.strokeActive)
        XCTAssertEqual(model.sourceImageId, "front")
        XCTAssertNil(view.textureBrush.sample(at: NSPoint(x: outside.x, y: outside.y), in: view))
        view.mouseDragged(with: try mouse(.leftMouseDragged, at: outside))
        view.keyDown(with: try key(124))
        view.mouseUp(with: try mouse(.leftMouseUp, at: outside))
        XCTAssertFalse(model.strokeActive)
        XCTAssertEqual(model.painting.strokes.count, 1)
        XCTAssertEqual(model.painting.strokes.first?.sourceImageId, "front")
        XCTAssertEqual(model.painting.strokes.first?.samples.count, 1, "Only the in-frame stamp is recorded")

        let blocker = SCNNode(geometry: SCNBox(width: 0.5, height: 0.5, length: 0.5, chamferRadius: 0))
        blocker.position = SCNVector3(0, 0, -2)
        artifact.addChildNode(blocker)
        _ = view.snapshot()
        XCTAssertNil(view.textureBrush.sample(at: NSPoint(x: centre.x, y: centre.y), in: view))
    }

    @MainActor
    func testRestorationMaskClipsBrushFootprintToSourceCoverage() async throws {
        let vertices = [SCNVector3(-1, -1, 4), SCNVector3(1, -1, 4), SCNVector3(0, 1, 4), SCNVector3(5, 0, 4)]
        let artifact = SCNNode(
            geometry: SCNGeometry(
                sources: [SCNGeometrySource(vertices: vertices)],
                elements: [SCNGeometryElement(indices: [Int32(0), 1, 2, 1, 3, 2], primitiveType: .triangles)]))
        let scene = SCNScene()
        scene.rootNode.addChildNode(artifact)
        // Keep the sampled vertices inside a surface, away from ray/triangle edge rounding.
        let surroundingSurface = SCNNode(geometry: SCNPlane(width: 20, height: 20))
        surroundingSurface.position.z = 4
        artifact.addChildNode(surroundingSurface)
        let view = SCNView(frame: NSRect(x: 0, y: 0, width: 100, height: 100))
        view.scene = scene
        _ = view.snapshot()
        let strokes = [
            TexturePriorityStroke(
                weight: 4,
                samples: [
                    TextureBrushSample(centre: [0, 0, 4], normal: [0, 0, -1], radius: 12, depth: 1)
                ])
        ]
        let source = try XCTUnwrap(CropPointSource(node: artifact))
        let preview = try TexturePriorityPreview(source: source, strokes: strokes)
        XCTAssertEqual(preview.positions.count, 4)
        let clipped = try await RestorationMaskPreview().clip(
            preview, strokes: strokes, sources: ["front"], data: inspection(), artifact: artifact)
        XCTAssertEqual(clipped.positions.count, 3)
        XCTAssertFalse(
            clipped.positions.contains { $0.x > 4 }, "Brush edges cannot mark areas outside the source photo")
    }

    private func inspection() throws -> CameraInspectionData {
        let ids = ["front", "outside", "behind", "side", "disabled", "discarded", "unregistered"]
        let photos = try ids.map { id in
            try JSONDecoder().decode(
                Photo.self,
                from: Data(
                    """
                    {"id":"\(id)","name":"\(id).jpg","source":"photo.jpg","preview":"preview.jpg",
                     "width":100,"height":80,"camera":"test","focalPixels":50,"enabled":\(id != "disabled"),
                     "discarded":\(id == "discarded"),"sets":[],"metadata":{}}
                    """.utf8))
        }
        let positions: [[Double]] = [[0, 0, 0], [20, 0, 0], [0, 0, 8], [2, 0, 0], [0, 0, 0], [0, 0, 0]]
        let cameras = zip(ids, positions).map { id, position in
            CameraPose(
                imageId: id, centre: position, rotation: [1, 0, 0, 0, 1, 0, 0, 0, 1], focalPixels: 50, source: "test")
        }
        return CameraInspectionData(root: URL(fileURLWithPath: "/tmp"), cameras: cameras, photos: photos)
    }

    private func key(_ code: UInt16) throws -> NSEvent {
        try XCTUnwrap(
            NSEvent.keyEvent(
                with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0,
                context: nil, characters: "", charactersIgnoringModifiers: "", isARepeat: false, keyCode: code))
    }

    private func mouse(_ type: NSEvent.EventType, at point: SCNVector3) throws -> NSEvent {
        try XCTUnwrap(
            NSEvent.mouseEvent(
                with: type, location: NSPoint(x: point.x, y: point.y), modifierFlags: .option, timestamp: 1,
                windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1))
    }
}
