import EchoMobile
import EchoTestSupport
import XCTest

final class SpatialCoverageTests: XCTestCase {
    func testCloudBinsConserveSamplesAndIgnoreInvalidPoints() throws {
        let points: [[Double]] = [[0, 0, 0], [0, 1, 0], [10, 0, 10], [.nan, 0, 0], [1]]
        let coverage = try SpatialCoverage(points: points, resolution: 4)
        XCTAssertEqual(coverage.sampleCount, 3)
        XCTAssertEqual(coverage.cells.reduce(0) { $0 + $1.value }, 3)
        XCTAssertEqual(coverage.cells.count, 16)
        XCTAssertEqual(coverage.histogram.reduce(0, +), 16)
        XCTAssertEqual(coverage.histogram[0], 14)
        XCTAssertEqual(coverage.maximum, 2)
        XCTAssertFalse(coverage.isSurface)
    }

    func testMeshAreaIsConservedAndLocalDegenerateFootprintRemainsFinite() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let mesh = try MobileMeshReader().read(source)
        let coverage = try SpatialCoverage(points: [], mesh: mesh)
        XCTAssertTrue(coverage.isSurface)
        XCTAssertEqual(
            coverage.cells.reduce(0) { $0 + $1.value }, MobileMeshInspection(mesh: mesh).surfaceArea, accuracy: 0.00001)
        XCTAssertTrue(
            coverage.cells.allSatisfy { $0.sizeX.isFinite && $0.sizeZ.isFinite && $0.sizeX > 0 && $0.sizeZ > 0 })
        XCTAssertThrowsError(try SpatialCoverage(points: []))
    }
}
