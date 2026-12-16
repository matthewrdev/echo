import EchoMobile
import Foundation
import XCTest

final class PlannedTrackTests: XCTestCase {
    func testImportKeepsSegmentsSeparateAndPreservesPreviousPlanOnFailure() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("Ground scan.gpx")
        let xml = """
            <gpx xmlns="http://www.topografix.com/GPX/1/1">
            <wpt lat="1" lon="2"/><trk>
            <trkseg><trkpt lat="0" lon="0"/><trkpt lat="0" lon="0.001"/></trkseg>
            <trkseg><trkpt lat="0" lon="0.003"/><trkpt lat="0" lon="0.004"/></trkseg>
            </trk></gpx>
            """
        try Data(xml.utf8).write(to: file)
        let store = PlannedTrackStore(directory: folder)
        XCTAssertNil(try store.load())
        let track = try store.importTrack(from: file)
        XCTAssertEqual(track.name, "Ground scan.gpx")
        XCTAssertEqual(track.shapes.count, 2)
        XCTAssertTrue(track.shapes.allSatisfy { !$0.closed })
        XCTAssertEqual(track.length, 222.4, accuracy: 0.1)
        XCTAssertEqual(track.distance(from: .init(latitude: 0.0001, longitude: 0.0005)), 11.12, accuracy: 0.1)
        XCTAssertEqual(track.distance(from: .init(latitude: 0, longitude: 0.002)), 111.2, accuracy: 0.1)

        try Data(#"<gpx><wpt lat="1" lon="2"/></gpx>"#.utf8).write(to: file)
        XCTAssertThrowsError(try store.importTrack(from: file))
        try FileManager.default.removeItem(at: file)
        XCTAssertEqual(try PlannedTrackStore(directory: folder).load(), track)
        try store.save(nil)
        XCTAssertNil(try store.load())
    }

    func testRejectsInvalidSavedGeometry() throws {
        let empty = #"{"name":"invalid","segments":[[]]}"#
        XCTAssertThrowsError(try JSONDecoder().decode(PlannedTrack.self, from: Data(empty.utf8)))
        let point = FlightCoordinate(latitude: -36.75, longitude: 141.84)
        XCTAssertThrowsError(try PlannedTrack(name: "duplicate", segments: [[point, point]]))
        XCTAssertThrowsError(try PlannedTrack(name: "invalid", segments: [[point, .init(latitude: 98, longitude: 0)]]))
    }
}
