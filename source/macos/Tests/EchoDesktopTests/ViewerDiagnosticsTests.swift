import EchoTestSupport
import EchoRendering
import SceneKit
import XCTest

@testable import EchoDesktop

final class ViewerDiagnosticsTests: XCTestCase {
    func testUVSeamsAreWeldedBeforeCountingBoundaries() throws {
        let geometry = SCNGeometry(
            sources: [
                SCNGeometrySource(vertices: [
                    SCNVector3(0, 0, 0), SCNVector3(1, 0, 0), SCNVector3(1, 1, 0),
                    SCNVector3(0, 0, 0), SCNVector3(1, 1, 0), SCNVector3(0, 1, 0),
                ])
            ], elements: [SCNGeometryElement(indices: [UInt32(0), 1, 2, 3, 4, 5], primitiveType: .triangles)])
        let report = try analyze(geometry)
        XCTAssertEqual(report.weldedVertexCount, 4)
        XCTAssertEqual(report.boundaryEdgeCount, 4)
        XCTAssertEqual(report.componentCount, 1)
        XCTAssertEqual(report.components[0].perimeter, 4, accuracy: 0.0001)
        XCTAssertTrue(report.components[0].closedLoop)
    }

    func testClosedTetrahedronHasNoBoundary() throws {
        let geometry = SCNGeometry(
            sources: [
                SCNGeometrySource(vertices: [
                    SCNVector3(0, 0, 0), SCNVector3(1, 0, 0), SCNVector3(0, 1, 0), SCNVector3(0, 0, 1),
                ])
            ],
            elements: [
                SCNGeometryElement(indices: [UInt32(0), 2, 1, 0, 1, 3, 1, 2, 3, 2, 0, 3], primitiveType: .triangles)
            ])
        let report = try analyze(geometry)
        XCTAssertEqual(report.boundaryEdgeCount, 0)
        XCTAssertEqual(report.nonManifoldEdgeCount, 0)
    }

    func testNonManifoldEdgeIsReported() throws {
        let geometry = SCNGeometry(
            sources: [
                SCNGeometrySource(vertices: [
                    SCNVector3(0, 0, 0), SCNVector3(1, 0, 0), SCNVector3(0, 1, 0),
                    SCNVector3(0, -1, 0), SCNVector3(0, 0, 1),
                ])
            ], elements: [SCNGeometryElement(indices: [UInt32(0), 1, 2, 1, 0, 3, 0, 1, 4], primitiveType: .triangles)])
        XCTAssertEqual(try analyze(geometry).nonManifoldEdgeCount, 1)
    }

    func testBackFaceToggleAffectsOnlyArtifactMaterials() throws {
        let scene = SCNScene()
        let artifact = SCNNode(geometry: SCNBox(width: 1, height: 1, length: 1, chamferRadius: 0))
        artifact.name = "artifact"
        scene.rootNode.addChildNode(artifact)
        let overlay = SCNNode(geometry: SCNPlane(width: 1, height: 1))
        overlay.geometry?.firstMaterial?.isDoubleSided = true
        scene.rootNode.addChildNode(overlay)
        let before = artifact.geometry?.elements.map(\.data)
        MeshFaceVisibility().apply(to: scene, showBackFaces: false)
        XCTAssertFalse(try XCTUnwrap(artifact.geometry?.firstMaterial).isDoubleSided)
        XCTAssertTrue(try XCTUnwrap(overlay.geometry?.firstMaterial).isDoubleSided)
        XCTAssertEqual(artifact.geometry?.elements.map(\.data), before)
        MeshFaceVisibility().apply(to: scene, showBackFaces: true)
        XCTAssertTrue(try XCTUnwrap(artifact.geometry?.firstMaterial).isDoubleSided)
    }

    func testStandaloneSidecarStartsOnPhotographedSide() async throws {
        let file = try GlbAssetFixture().make(textureSource: 1)
        let sidecar = file.deletingPathExtension().appendingPathExtension("geo.json")
        defer {
            try? FileManager.default.removeItem(at: file)
            try? FileManager.default.removeItem(at: sidecar)
        }
        try Data(
            #"{"schemaVersion":1,"axisConvention":"X east, Y up, Z south","referenced":true,"cameras":[{"imageId":"test","centre":[0,0,-20],"rotation":[],"focalPixels":100,"source":"test"}]}"#
                .utf8
        ).write(to: sidecar)
        let result = try await StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory()).load(file)
        let camera = try XCTUnwrap(result.scene?.rootNode.childNode(withName: "viewer-camera", recursively: false))
        XCTAssertLessThan(camera.position.z, 0)
        XCTAssertTrue(result.metricScale)
    }

    private func analyze(_ geometry: SCNGeometry) throws -> MeshBoundaryReport {
        try MeshBoundaryAnalyzer().analyze(
            [
                DiagnosticMeshPart(
                    vertices: XCTUnwrap(geometry.sources(for: .vertex).first),
                    elements: geometry.elements, transform: matrix_identity_float4x4)
            ], limit: 20)
    }
}
