import XCTest

@testable import EchoMobileApp

final class ModelPlacementTests: XCTestCase {
    func testBaseCentreAndMetricPlacement() throws {
        let layout = try XCTUnwrap(ModelPlacement(minimum: [-4, -1, 2], maximum: [6, 5, 4], metric: true))
        XCTAssertEqual(layout.pivot, [1, -1, 3])
        XCTAssertEqual(layout.scale(fullSize: true), 1)
        XCTAssertEqual(layout.scale(fullSize: false), 0.06, accuracy: 0.0001)
    }

    func testUnknownScaleRemainsTabletopAndRejectsEmptyBounds() throws {
        let layout = try XCTUnwrap(ModelPlacement(minimum: .zero, maximum: [1, 2, 1], metric: false))
        XCTAssertEqual(layout.scale(fullSize: true), 0.3, accuracy: 0.0001)
        XCTAssertNil(ModelPlacement(minimum: .zero, maximum: .zero, metric: true))
    }
}
