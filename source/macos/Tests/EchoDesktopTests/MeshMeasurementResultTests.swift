import Foundation
import XCTest

@testable import EchoDesktop

final class MeshMeasurementResultTests: XCTestCase {
    func testOpenModelRetainsSourceAndReportsNoVolume() throws {
        let result = try JSONDecoder().decode(
            MeshMeasurementResult.self,
            from: Data(
                """
                {"runId":"open","surfaceKind":"model","sourceArtifact":"mesh.json","lengthUnit":"model units","faces":3,"components":1,"boundaryEdges":3,
                "nonManifoldEdges":0,"windingConflicts":0,"degenerateFaces":0,
                "surfaceArea":1,"enclosedVolume":null,"closed":false,"volumeDefinition":"Open model"}
                """.utf8))
        XCTAssertEqual(result.surfaceKind, .model)
        XCTAssertEqual(result.sourceArtifact, "mesh.json")
        XCTAssertEqual(result.surfaceTitle, "Model")
        XCTAssertNil(result.enclosedVolume)
        XCTAssertEqual(result.areaUnit, "model units²")
        XCTAssertEqual(result.volumeUnit, "model units³")
    }

    func testHullMeasurementsRetainTheirSourceAndMetricUnits() throws {
        let result = try JSONDecoder().decode(
            MeshMeasurementResult.self,
            from: Data(
                """
                {"runId":"retained-run","lengthUnit":"metres","surfaceKind":"inferredHull",
                "sourceArtifact":"artifacts/mesh/saved/hull.json","faces":4,"components":1,
                "boundaryEdges":0,"nonManifoldEdges":0,"windingConflicts":0,"degenerateFaces":0,
                "surfaceArea":2,"enclosedVolume":0.1666666667,"closed":true,
                "volumeDefinition":"Includes inferred closure, not measured surfaces."}
                """.utf8))
        XCTAssertEqual(result.runId, "retained-run")
        XCTAssertEqual(result.surfaceTitle, "Inferred hull")
        XCTAssertEqual(result.sourceArtifact, "artifacts/mesh/saved/hull.json")
        XCTAssertEqual(result.areaUnit, "m²")
        XCTAssertEqual(result.volumeUnit, "m³")
        XCTAssertTrue(result.volumeDefinition.contains("not measured surfaces"))
    }
}
