import EchoMobile
import XCTest

final class ReviewFramingTests: XCTestCase {
    func testDistantSparseOutlierDoesNotShrinkTheSubjectButCamerasRemainInFrame() {
        let points = (0..<100).map { [Double($0 % 10), Double($0 / 10), 0] } + [[9000, 9000, 9000]]
        let framing = ReviewFraming(points: points, cameraCentres: [[-20, 0, 0]])
        XCTAssertEqual(framing.extent, 29)
        XCTAssertEqual(framing.centre, [-5.5, 4.5, 0])
    }

    func testSmallModelsRetainFullBoundsAndEmptyReviewsHaveFiniteFraming() {
        let model = ReviewFraming(points: [[-2, -3, -4], [8, 9, 10]], cameraCentres: [])
        XCTAssertEqual(model.centre, [3, 3, 3])
        XCTAssertEqual(model.extent, 14)
        let empty = ReviewFraming(points: [], cameraCentres: [])
        XCTAssertEqual(empty.centre, [0, 0, 0])
        XCTAssertGreaterThan(empty.extent, 0)
    }
}
