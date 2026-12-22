import EchoRendering
import Metal
import SceneKit
import XCTest
import simd

@testable import EchoDesktop

final class SurfaceHoleTests: XCTestCase {
    @MainActor
    func testHolesModeIsOfferedOnlyForSurfaceStages() async {
        let model = ArtifactViewModel(reader: ArtifactReaderFactory().make())
        for stage in [PipelineStage.mesh, .texture, .export, .cloud, .fusion] {
            await model.configure(root: "/tmp", run: nil, stage: stage)
            XCTAssertEqual(model.modes.contains("Holes"), [.mesh, .texture, .export].contains(stage))
            XCTAssertNotEqual(model.mode, "Holes")
        }
    }

    private func ring() -> Surface {
        Surface(
            vertices: [
                [-2, -2, 0], [2, -2, 0], [2, 2, 0], [-2, 2, 0],
                [-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0],
            ],
            faces: [
                [0, 1, 5], [0, 5, 4], [1, 2, 6], [1, 6, 5],
                [2, 3, 7], [2, 7, 6], [3, 0, 4], [3, 4, 7],
            ], sourceImages: [])
    }

    func testInteriorRimSurvivesEveryVertexSplitAndReversedWinding() throws {
        let original = ring()
        for reversed in [false, true] {
            let vertices = original.faces.flatMap { face in face.map { original.vertices[$0] } }
            let faces = original.faces.indices.map { index -> [Int] in
                let a = index * 3
                return reversed ? [a, a + 2, a + 1] : [a, a + 1, a + 2]
            }
            let surface = Surface(vertices: vertices, faces: faces, sourceImages: [])
            let holes = try SurfaceHoleDetector.find(in: surface)
            XCTAssertEqual(holes.count, 1)
            let opening = try XCTUnwrap(holes.first)
            XCTAssertEqual(opening.edges.count, 4)
            XCTAssertEqual(opening.centre, .zero)
            XCTAssertEqual(opening.radius, sqrt(2), accuracy: 1e-9)
            XCTAssertEqual(opening.projectedArea, 4)
            XCTAssertEqual(opening.normal.z, reversed ? -1 : 1)
            for edge in opening.edges {
                let vertex = vertices[faces[edge / 3][edge % 3]]
                XCTAssertEqual(abs(vertex[0]), 1)
                XCTAssertEqual(abs(vertex[1]), 1)
            }
        }
    }

    func testClosedSurfaceOpenCropAndMinorFragmentsDoNotProduceHoles() throws {
        let source = ring()
        let closed = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]],
            faces: [[0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]], sourceImages: [])
        let crop = Surface(vertices: source.vertices, faces: Array(source.faces.dropLast(2)), sourceImages: [])
        let fragment = Surface(
            vertices: source.vertices + [[0, 0, 1], [10, 0, 1], [0, 10, 1]],
            faces: source.faces + [[8, 9, 10]], sourceImages: [])
        for surface in [closed, crop, fragment] {
            XCTAssertTrue(try SurfaceHoleDetector.find(in: surface).isEmpty)
        }
    }

    func testTriangularHoleOnVerticalSurfaceAndNonManifoldEdge() throws {
        let source = ring()
        let vertices = source.vertices.map { [$0[0], 0.0, $0[1]] }
        let faces = source.faces + [[4, 5, 6]]
        let triangle = Surface(vertices: vertices, faces: faces, sourceImages: [])
        let holes = try SurfaceHoleDetector.find(in: triangle)
        XCTAssertEqual(holes.map(\.projectedArea), [2])
        XCTAssertEqual(holes.first?.edges.count, 3)
        let nonManifold = Surface(vertices: vertices, faces: faces + [[4, 5, 6]], sourceImages: [])
        XCTAssertTrue(try SurfaceHoleDetector.find(in: nonManifold).isEmpty)
    }

    func testTouchingHolesAreSeparateAndLargestComesFirst() throws {
        var vertices: [[Double]] = []
        var faces: [[Int]] = []
        for y in 0...5 {
            for x in 0...5 {
                vertices.append([Double(x), Double(y), 0])
                guard x < 5, y < 5 else { continue }
                if x == 1 && y == 1 { continue }
                if (2...3).contains(x) && (2...3).contains(y) { continue }
                let a = y * 6 + x
                faces.append([a, a + 1, a + 7])
                faces.append([a, a + 7, a + 6])
            }
        }
        let surface = Surface(vertices: vertices, faces: faces, sourceImages: [])
        let holes = try SurfaceHoleDetector.find(in: surface)
        XCTAssertEqual(holes.map(\.projectedArea), [4, 1])
        XCTAssertEqual(holes.map { $0.edges.count }, [8, 4])
    }

    @MainActor
    func testRimHighlightPreservesPickingSectionsAndTheOpening() throws {
        guard let device = MTLCreateSystemDefaultDevice() else { throw XCTSkip("Requires Metal") }
        let surface = ring()
        let scene = NativeSceneFactory().make(
            reconstruction: nil, points: [], photos: [], root: FileManager.default.temporaryDirectory,
            surface: surface, meshMode: .holes)
        let node = try XCTUnwrap(scene.rootNode.childNode(withName: "artifact", recursively: false))
        let geometry = try XCTUnwrap(node.geometry)
        XCTAssertEqual(geometry.elements.count, 1)
        XCTAssertEqual(geometry.elements.first?.primitiveCount, surface.faces.count)
        XCTAssertNotNil(MeshSectionReader(geometry))

        scene.background.contents = NSColor.black
        scene.rootNode.childNode(withName: "ground-grid", recursively: false)?.removeFromParentNode()
        let camera = try XCTUnwrap(scene.rootNode.childNode(withName: "viewer-camera", recursively: false))
        camera.position = SCNVector3(0, 0, 5)
        camera.eulerAngles = SCNVector3Zero
        camera.camera?.usesOrthographicProjection = true
        camera.camera?.orthographicScale = 2.5
        let renderer = SCNRenderer(device: device, options: nil)
        renderer.scene = scene
        renderer.pointOfView = camera
        let image = renderer.snapshot(atTime: 0, with: CGSize(width: 200, height: 200), antialiasingMode: .none)
        let options: [SCNHitTestOption: Any] = [.rootNode: node, .backFaceCulling: false]
        XCTAssertTrue(renderer.hitTest(CGPoint(x: 100, y: 100), options: options).isEmpty)
        XCTAssertFalse(renderer.hitTest(CGPoint(x: 160, y: 100), options: options).isEmpty)
        let bitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(image.tiffRepresentation)))
        func sample(_ x: Int) throws -> NSColor {
            try XCTUnwrap(bitmap.colorAt(x: x, y: 100)?.usingColorSpace(.deviceRGB))
        }
        XCTAssertLessThan(try sample(100).redComponent, 0.05)
        XCTAssertGreaterThan(try sample(141).redComponent, 0.9)
        XCTAssertLessThan(try sample(141).blueComponent, 0.3)
        XCTAssertLessThan(try sample(179).redComponent, 0.8)
    }

    @MainActor
    func testSavedStagesMatchTopologyAndFocusLargestOpening() async throws {
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_TEST_HOLE_ARTIFACTS"] else {
            throw XCTSkip("Set ECHO_TEST_HOLE_ARTIFACTS to a folder with saved mesh, texture and export folders.")
        }
        let root = URL(fileURLWithPath: path)
        let project = ProjectData(
            id: "test", name: "Test", revision: 1, images: [], settings: ProcessingSettings(), hints: [])
        let run = RunData(
            id: "saved", status: "completed", target: "export", snapshot: project,
            artifacts: ["mesh": "mesh", "texture": "texture", "export": "export"], error: nil)
        let reader = ArtifactReaderFactory().make()
        for stage in [PipelineStage.mesh, .texture, .export] {
            let presentation = try await reader.load(
                root: root, run: run, stage: stage, unit: nil, mode: "Holes", slice: 0)
            let holes = try XCTUnwrap(presentation.holes)
            let report = stage == .export ? "export/cliff.report.json" : "mesh/mesh.report.json"
            let json = try JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent(report)))
            let topology = try XCTUnwrap((json as? [String: Any])?["topology"] as? [String: Any])
            XCTAssertEqual(holes.count, topology["interiorHoles"] as? Int, stage.rawValue)
            guard let largest = holes.first else { continue }
            let view = ArtifactSceneView(frame: NSRect(x: 0, y: 0, width: 1100, height: 720))
            view.scene = try XCTUnwrap(presentation.scene)
            view.pointOfView = try XCTUnwrap(
                view.scene?.rootNode.childNode(withName: "viewer-camera", recursively: false))
            let controller = SceneViewportController()
            controller.view = view
            controller.focus(on: largest)
            // SceneKit projects through the last rendered camera transform.
            let snapshot = view.snapshot()
            let centre = view.projectPoint(SCNVector3(largest.centre.x, largest.centre.y, largest.centre.z))
            XCTAssertEqual(centre.x, view.bounds.midX, accuracy: 1)
            XCTAssertEqual(centre.y, view.bounds.midY, accuracy: 1)
            if let output = environment["ECHO_TEST_RENDER_DIR"] {
                let image = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(snapshot.tiffRepresentation)))
                let folder = URL(fileURLWithPath: output)
                try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
                try XCTUnwrap(image.representation(using: .png, properties: [:])).write(
                    to: folder.appendingPathComponent("\(stage.rawValue)-largest-hole.png"))
            }
        }
    }
}
