import EchoMaps
import EchoMobile
import XCTest

final class CaptureAreaLabelTests: XCTestCase {
    func testAnchorAvoidsConcaveNotch() throws {
        let ring = [
            MapCoordinate(latitude: 0, longitude: 0), MapCoordinate(latitude: 0, longitude: 6),
            MapCoordinate(latitude: 6, longitude: 6), MapCoordinate(latitude: 6, longitude: 5),
            MapCoordinate(latitude: 1, longitude: 5), MapCoordinate(latitude: 1, longitude: 2),
            MapCoordinate(latitude: 6, longitude: 2), MapCoordinate(latitude: 6, longitude: 0),
        ]
        let label = try XCTUnwrap(CaptureAreaLabel(id: "a", name: "Area", ring: ring, details: []))
        XCTAssertEqual(label.coordinate, MapCoordinate(latitude: 3, longitude: 1))
    }

    func testAnchorCrossesAntimeridian() throws {
        let ring = [
            MapCoordinate(latitude: 0, longitude: 179), MapCoordinate(latitude: 0, longitude: -179),
            MapCoordinate(latitude: 2, longitude: -179), MapCoordinate(latitude: 2, longitude: 179),
        ]
        let label = try XCTUnwrap(CaptureAreaLabel(id: "a", name: "Area", ring: ring, details: []))
        XCTAssertEqual(abs(label.coordinate.longitude), 180)
        XCTAssertNil(CaptureAreaLabel(id: "b", name: "Empty", ring: [], details: []))
    }
}
