import EchoTestSupport
import Foundation
import XCTest

@testable import EchoMobile

final class CoverageEvidenceTests: XCTestCase {
    func testDensityIsThreeDimensionalAndUnknownConfidenceRemainsUnknown() throws {
        let review = try makeReview()
        let density = try CoverageEvidence(review: review, metric: .density)
        XCTAssertEqual(density.bands, [3, 3, 3])
        XCTAssertEqual(try CoverageEvidence(review: review, metric: .confidence).bands, [1, 3, 0])
        XCTAssertEqual(try CoverageEvidence(review: review, metric: .photoCount).bands, [2, 0, 0])
        XCTAssertEqual(try CoverageEvidence(review: review, metric: .viewingAngle).bands, [3, 0, 0])
    }
    func testConfidenceValidationAndDistantSurfaceStayUnknown() throws {
        var review = try makeReview()
        review.pointConfidence = [0.2]
        XCTAssertThrowsError(try review.validate())
        review.pointConfidence = [0.2, 2, nil]
        XCTAssertThrowsError(try review.validate())
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let mesh = try MobileMeshReader().read(source)
        review = try makeReview()
        review.points = [[1000, 1000, 1000], [1001, 1000, 1000], [1000, 1001, 1000]]
        let evidence = try CoverageEvidence(review: review, metric: .density)
        XCTAssertTrue(try evidence.surfaceBands(mesh: mesh).allSatisfy { $0 == 0 })
    }
    func testResolutionRequiresMetricScaleAndTwoMeasuredFocals() throws {
        let original = try makeReview()
        XCTAssertEqual(try CoverageEvidence(review: original, metric: .resolution).bands, [0, 0, 0])
        var data = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(original)) as? [String: Any])
        data["georeferenced"] = true
        var cameras = try XCTUnwrap(data["cameras"] as? [[String: Any]])
        cameras[0]["focalPixels"] = 100
        func resolution() throws -> [Int] {
            data["cameras"] = cameras
            let review = try JSONDecoder().decode(
                DesktopReview.self, from: JSONSerialization.data(withJSONObject: data))
            return try CoverageEvidence(review: review, metric: .resolution).bands
        }
        XCTAssertEqual(try resolution(), [0, 0, 0])
        cameras[1]["focalPixels"] = 10
        XCTAssertEqual(try resolution(), [1, 0, 0])
        cameras[1]["focalPixels"] = 20
        XCTAssertEqual(try resolution(), [2, 0, 0])
        cameras[1]["focalPixels"] = 40
        XCTAssertEqual(try resolution(), [3, 0, 0])
        data["frame"] = "arbitrary scale"
        XCTAssertEqual(try resolution(), [0, 0, 0])
    }

    func testLocalSupportDeduplicatesCamerasAndProjectsOntoSavedTriangles() throws {
        var review = try makeReview()
        review.points[1] = [0.01, 0, 0]
        review.pointPhotos = [["a", "b"], ["a", "b"], []]
        let evidence = try CoverageEvidence(review: review, metric: .localPhotos)
        XCTAssertEqual(evidence.bands, [1, 1, 0])
        let vertices: [[Double]] = [[0, 0, 0], [0.1, 0, 0], [0, 0.1, 0]]
        let mesh = try MobileMesh.coverageSurface(vertices: vertices, faces: [[0, 1, 2]])
        XCTAssertEqual(try evidence.surfaceBands(mesh: mesh), [1])
        XCTAssertThrowsError(try MobileMesh.coverageSurface(vertices: vertices, faces: [[0, -1, 2]]))
    }

    @MainActor
    func testCoverageCameraFramesTheMeshAwayFromSparseObservations() throws {
        let evidence = try CoverageEvidence(review: makeReview(), metric: .viewingAngle)
        let mesh = try MobileMesh.coverageSurface(
            vertices: [[100, 0, 0], [108, 0, 0], [100, 6, 0]], faces: [[0, 1, 2]])
        let data = CoverageSceneData(evidence: evidence, mesh: mesh, bands: [0])
        let scene = try XCTUnwrap(CoverageSceneBuilder.make(data) as? CoverageReviewScene)
        XCTAssertGreaterThanOrEqual(scene.framingRadius, 4)
        let target = try XCTUnwrap(scene.rootNode.childNode(withName: "review-orbit-target", recursively: false))
        XCTAssertEqual(target.simdPosition.x, 104, accuracy: 0.01)
    }

    private func makeReview() throws -> DesktopReview {
        try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"Test","runId":"r","frame":"local","georeferenced":false,"cameras":[{"imageId":"a","centre":[-1,0,1],"rotation":[1,0,0,0,1,0,0,0,1]},{"imageId":"b","centre":[1,0,1],"rotation":[1,0,0,0,1,0,0,0,1]}],"points":[[0,0,0],[0,10,0],[0,20,0]],"pointPhotos":[["a","b"],[],[]],"pointConfidence":[0.2,0.8,null],"photos":[],"modelBytes":0}
                """.utf8))
    }
}
