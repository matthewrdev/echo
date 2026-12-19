import XCTest

@testable import EchoDesktop

final class VegetationMaskTests: XCTestCase {
    func testOnlyConsistentMultiviewBlocksBecomeExclusions() throws {
        let offset: Int64 = 1 << 20
        func key(_ x: Int64) -> Int64 {
            ((offset + x) << 42) | (offset << 21) | (offset + 4)
        }
        let grid = CloudSemanticGrid(
            cellSize: 0.5, keys: (-4...10).map { key(Int64($0)) },
            counts: Array(repeating: 5, count: 15),
            vegetation: Array(repeating: 0.9, count: 15),
            rock: (0..<15).map { $0 == 6 ? 0.8 : 0 },
            multipleViews: (0..<15).map { $0 != 10 })
        let boxes = try VegetationMaskSuggestions().boxes(in: grid)
        XCTAssertEqual(boxes.count, 1)
        let box = try XCTUnwrap(boxes.first)
        XCTAssertTrue(box.isValid)
        XCTAssertEqual(box.mode, .exclude)
        XCTAssertEqual(box.centreX, -1)
        XCTAssertEqual(box.centreY, 1)
        XCTAssertEqual(box.centreZ, 3)
        XCTAssertEqual(box.width, 2)
        XCTAssertEqual(box.depth, 2)
    }
}
