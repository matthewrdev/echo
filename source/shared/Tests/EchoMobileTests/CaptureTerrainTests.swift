import XCTest

@testable import EchoMobile

final class CaptureTerrainTests: XCTestCase {
    func testOfflineGridSamplingAndRemoval() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        var values = [Float](repeating: .nan, count: 512 * 512)
        values[0] = 0
        values[512 + 2] = 125.5
        values[values.count - 1] = -12
        let grid = CaptureTerrain(
            projectId: "test", sourceId: "local", name: "Survey", verticalDatum: "AHD",
            attribution: "Artist", columns: 512, rows: 512, west: 151, north: -33,
            longitudeStep: 0.0001, latitudeStep: 0.0001, samples: values.withUnsafeBytes { Data($0) })
        let store = CaptureTerrainStore(directory: directory)
        try store.save(grid)
        let loaded = try XCTUnwrap(store.load())
        XCTAssertEqual(loaded.verticalDatum, "AHD")
        XCTAssertEqual(loaded.elevation(latitude: -33, longitude: 151), 0)
        XCTAssertEqual(loaded.elevation(latitude: -33.00015, longitude: 151.00025), 125.5)
        XCTAssertEqual(loaded.elevation(latitude: -33.05115, longitude: 151.05115), -12)
        XCTAssertNil(loaded.elevation(latitude: -33.001, longitude: 151.001))
        XCTAssertNil(loaded.elevation(latitude: -32, longitude: 151))
        XCTAssertNil(loaded.elevation(latitude: .nan, longitude: 151))
        try store.remove()
        XCTAssertNil(try store.load())
    }
}
