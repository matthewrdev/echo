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
    private func makeReview() throws -> DesktopReview {
        try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"Test","runId":"r","frame":"local","georeferenced":false,"cameras":[{"imageId":"a","centre":[-1,0,1],"rotation":[1,0,0,0,1,0,0,0,1]},{"imageId":"b","centre":[1,0,1],"rotation":[1,0,0,0,1,0,0,0,1]}],"points":[[0,0,0],[0,10,0],[0,20,0]],"pointPhotos":[["a","b"],[],[]],"pointConfidence":[0.2,0.8,null],"photos":[],"modelBytes":0}
                """.utf8))
    }
}
