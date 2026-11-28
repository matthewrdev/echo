import EchoMobile
import XCTest

final class GhostPreviewProjectionTests: XCTestCase {
    func testAspectFillCroppingMapsReferenceToPortraitAndLandscapePreview() throws {
        let identity = [1.0, 0, 0, 0, 1, 0, 0, 0, 1]
        let portrait = try XCTUnwrap(
            GhostPreviewProjection.matrix(
                identity, source: CGSize(width: 1024, height: 768),
                preview: CGSize(width: 400, height: 800), frameAspect: 4.0 / 3.0))
        XCTAssertEqual(project(portrait, x: 512, y: 384).x, 200, accuracy: 0.001)
        XCTAssertEqual(project(portrait, x: 512, y: 384).y, 400, accuracy: 0.001)
        XCTAssertLessThan(project(portrait, x: 0, y: 0).x, 0)
        let rotation = [0.0, -1, 1, 1, 0, 0, 0, 0, 1]
        let landscape = try XCTUnwrap(
            GhostPreviewProjection.matrix(
                rotation, source: CGSize(width: 768, height: 1024),
                preview: CGSize(width: 800, height: 400), frameAspect: 4.0 / 3.0))
        XCTAssertEqual(project(landscape, x: 0, y: 0).x, 800, accuracy: 0.001)
        XCTAssertEqual(project(landscape, x: 0, y: 1024).x, 0, accuracy: 0.001)
        XCTAssertEqual(project(landscape, x: 384, y: 512).y, 200, accuracy: 0.001)
    }

    func testPerspectiveDenominatorSurvivesConversionToPreviewPixels() throws {
        let transform = [0.92, 0.06, 0.04, -0.04, 0.95, 0.03, 0.12, -0.08, 1]
        let matrix = try XCTUnwrap(
            GhostPreviewProjection.matrix(
                transform, source: CGSize(width: 1024, height: 768),
                preview: CGSize(width: 640, height: 480), frameAspect: 4.0 / 3.0))
        let actual = project(matrix, x: 1024, y: 768)
        XCTAssertEqual(actual.x, (0.92 + 0.06 + 0.04) / 1.04 * 640, accuracy: 0.001)
        XCTAssertEqual(actual.y, (-0.04 + 0.95 + 0.03) / 1.04 * 480, accuracy: 0.001)
        XCTAssertNil(GhostPreviewProjection.matrix([], source: .zero, preview: .zero, frameAspect: .nan))
    }

    private func project(_ matrix: [Double], x: Double, y: Double) -> CGPoint {
        let divisor = matrix[6] * x + matrix[7] * y + matrix[8]
        return CGPoint(
            x: (matrix[0] * x + matrix[1] * y + matrix[2]) / divisor,
            y: (matrix[3] * x + matrix[4] * y + matrix[5]) / divisor)
    }
}
