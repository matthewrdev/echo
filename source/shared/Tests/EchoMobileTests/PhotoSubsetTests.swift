import EchoMobile
import Foundation
import XCTest

final class PhotoSubsetTests: XCTestCase {
    func testSpacingKeepsEndpointsAndCapsCount() {
        let photos = (0..<10).map { URL(fileURLWithPath: "/photos/\($0).jpg") }
        XCTAssertEqual(
            PhotoSubsetSelector.evenlySpaced(photos, count: 4), [photos[0], photos[3], photos[6], photos[9]])
        XCTAssertEqual(PhotoSubsetSelector.evenlySpaced(photos, count: 100), photos)
        XCTAssertEqual(PhotoSubsetSelector.evenlySpaced(photos, count: 0), [])
        XCTAssertEqual(PhotoSubsetSelector.evenlySpaced([], count: 3), [])
    }

    func testTrimmingPreservesMinimumAndOriginalOrder() {
        let photos = (0..<5).map { URL(fileURLWithPath: "/photos/\($0).jpg") }
        XCTAssertEqual(PhotoSubsetSelector.retainMinimum([photos[4]], from: photos), [photos[0], photos[1], photos[4]])
        XCTAssertEqual(PhotoSubsetSelector.retainMinimum([], from: Array(photos.prefix(2))), Array(photos.prefix(2)))
    }

    func testLegacyConfigurationAndSamplingRoundTrip() throws {
        let decoder = JSONDecoder()
        var config = try decoder.decode(CaptureProcessingConfiguration.self, from: Data("{\"settings\":{}}".utf8))
        XCTAssertEqual(config.subset.method, .coverage)
        config.subset.method = .likeness
        config.subset.targetCount = 25
        config.subset.likeness.apply("Conservative")
        let decoded = try decoder.decode(CaptureProcessingConfiguration.self, from: JSONEncoder().encode(config))
        XCTAssertEqual(decoded.subset, config.subset)
        XCTAssertEqual(decoded.subset.likeness.strength, "Conservative")
    }
}
