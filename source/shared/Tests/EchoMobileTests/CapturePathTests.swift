import XCTest

@testable import EchoMobile

final class CapturePathTests: XCTestCase {
    func testPathRejectsJitterAndSeparatesGapsAndSessions() throws {
        var path = CapturePath()
        XCTAssertFalse(path.record(pose(0, accuracy: 80), continuing: false))
        XCTAssertTrue(path.record(pose(0), continuing: false))
        XCTAssertFalse(path.record(pose(0.000001), continuing: true))
        XCTAssertTrue(path.record(pose(0.0001), continuing: true))
        XCTAssertTrue(path.record(pose(0.05), continuing: true))
        XCTAssertTrue(path.record(pose(0.0501), continuing: false))
        XCTAssertEqual(path.segments.map(\.count), [2, 1, 1])
        let arrow = try XCTUnwrap(path.shapes.last)
        XCTAssertEqual(arrow.coordinates.count, 3)
        XCTAssertLessThan(arrow.coordinates[0].latitude, arrow.coordinates[1].latitude)
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let capture = try library.create(name: "Walk")
        try library.saveCapturePath(path, in: capture)
        XCTAssertEqual(try library.capturePath(in: capture), path)
    }

    private func pose(_ latitude: Double, accuracy: Double = 5) -> PhotoLocation {
        PhotoLocation(latitude: latitude, longitude: 0, accuracy: accuracy, heading: nil)
    }
}
