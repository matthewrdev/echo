import Foundation
import XCTest

@testable import EchoMobile

final class FlightComparisonTests: XCTestCase {
    func testCompressedKMZAndComparisonRoundTripPreserveOriginal() throws {
        let data = Data(
            base64Encoded:
                "UEsDBBQAAAAIACiGjF0ehSGrhAAAALwAAAAHAAAAZG9jLmttbE2OzQrCMBCEX6X0XLP9QRBZ9+TRg+AThLrU0GRTkpX6+FZBzO0bGOYbnIOvXsFLPtUP1eUIsK6riQvL5LIRVtga0Ju+JjzH8RlYlPDq7cjBpplQbGDasiB8ES9O+KbJyUQ4xpjuTqxypm7fNbthaA5ttaFp219EKGsI5QAUJvj7P6foDVBLAQIUAxQAAAAIACiGjF0ehSGrhAAAALwAAAAHAAAAAAAAAAAAAACAAQAAAABkb2Mua21sUEsFBgAAAAABAAEANQAAAKkAAAAAAA=="
        )!
        let plan = try FlightDocumentReader().read(data: data, name: "plan.kmz")
        XCTAssertEqual(plan.original, data)
        XCTAssertEqual(plan.geometries.count, 1)
        XCTAssertEqual(plan.geometries[0].coordinates[0].altitude, 80)
        let exported = try FlightKMLWriter.comparison(plan: plan, actual: nil)
        let roundTrip = try FlightDocumentReader().read(data: exported, name: "comparison.kmz")
        XCTAssertEqual(roundTrip.geometries[0].coordinates[0].longitude, 151)
        XCTAssertEqual(roundTrip.geometries[0].coordinates[0].altitude, 0)
        var corrupt = data
        corrupt[40] ^= 0xff
        XCTAssertThrowsError(try FlightDocumentReader().read(data: corrupt, name: "corrupt.kmz"))
    }

    func testDJIWaypointsAreOrderedWithinFoldersWithoutGuessingOtherPointPaths() throws {
        let xml = """
            <kml xmlns:wpml="http://www.dji.com/wpmz/1.0.2"><Document><Folder><wpml:executeHeightMode>relativeToStartPoint</wpml:executeHeightMode>
            <Placemark><Point><coordinates>151.001,-33</coordinates></Point><wpml:index>1</wpml:index><wpml:executeHeight>50</wpml:executeHeight></Placemark>
            <Placemark><Point><coordinates>151,-33</coordinates></Point><wpml:index>0</wpml:index><wpml:executeHeight>40</wpml:executeHeight></Placemark>
            </Folder><Placemark><Point><coordinates>152,-34</coordinates></Point></Placemark></Document></kml>
            """
        let result = try FlightDocumentReader().read(data: Data(xml.utf8), name: "waylines.wpml")
        let lines = result.geometries.filter { $0.kind == "line" }
        XCTAssertEqual(lines.count, 1)
        XCTAssertEqual(lines[0].coordinates.map(\.longitude), [151, 151.001])
        XCTAssertEqual(lines[0].coordinates.map(\.altitude), [40, 50])
        XCTAssertEqual(lines[0].altitudeMode, "relativeToStartPoint")
    }

    func testGPXSegmentsStayDisconnectedAndOffsetsAreHorizontal() throws {
        let gpx =
            "<gpx><trk><trkseg><trkpt lat=\"0.0001\" lon=\"0\"/><trkpt lat=\"0.0001\" lon=\"0.001\"/></trkseg><trkseg><trkpt lat=\"0.0001\" lon=\"0.002\"/><trkpt lat=\"0.0001\" lon=\"0.003\"/></trkseg></trk></gpx>"
        let actual = try FlightDocumentReader().read(data: Data(gpx.utf8), name: "actual.gpx")
        XCTAssertEqual(actual.geometries.count, 2)
        let plan = FlightDocument(
            name: "Plan",
            geometries: [
                FlightGeometry(
                    name: "Route", kind: "line",
                    coordinates: [
                        .init(latitude: 0, longitude: 0, altitude: 100),
                        .init(latitude: 0, longitude: 0.003, altitude: 100),
                    ])
            ])
        let comparison = try FlightComparison(plan: plan, actual: actual, tolerance: 20)
        XCTAssertEqual(comparison.meanDeviation, 11.1195, accuracy: 0.01)
        XCTAssertEqual(comparison.withinTolerance, 1)
        XCTAssertLessThan(comparison.plannedRouteVisited, 0.9, "A missing GPX segment must not become a flown bridge")
        XCTAssertGreaterThan(comparison.plannedRouteVisited, 0.6)
    }

    func testDJIMissionKeepsBoundaryWithoutDuplicatingTemplateWaypoints() throws {
        let bytes = Data(
            base64Encoded:
                "UEsDBBQAAAAIAEWHjF1jX2NXlwAAADABAAARAAAAd3Btei90ZW1wbGF0ZS5rbWxtUEEKwkAM/EofoKaleAs5iBfBQ9EXrNtQlnYT2HYL+3utFF2spxmSSWYS7P1AeFYbPctE2AzGsjehJxTjme4xzJyKh0ZpTUgI7yo2OqROhVDjxOG0di8j4dUJm3Bz0hFa1dA6MROPVB2r3b6uixceynLDFyxWDUI+iJCvhI0hfLJAFj6n6pbL/oT5NVqV+R74vgaWVz0BUEsDBBQAAAAIAEWHjF3eCqcLkAAAACQBAAASAAAAd3Btei93YXlsaW5lcy53cG1sjZDBDsIgEER/xfSsLNh4aVZOxrO/QIBELLANxdD49dJEIxejt92dyb7M4Bj8Zgk+zkOZgj9215ynAaCUwszNMU0BqvAAwTjbdxJPpO/BxizxTN7YJPHilbZBpbGO5FZFEyXjosp2luIgtru+R2iPCC/nyhxcNHaRHKHZqqN5+4vAOP+TIr5T4B0IPhmh1iOfUEsBAhQDFAAAAAgARYeMXWNfY1eXAAAAMAEAABEAAAAAAAAAAAAAAIABAAAAAHdwbXovdGVtcGxhdGUua21sUEsBAhQDFAAAAAgARYeMXd4KpwuQAAAAJAEAABIAAAAAAAAAAAAAAIABxgAAAHdwbXovd2F5bGluZXMud3BtbFBLBQYAAAAAAgACAH8AAACGAQAAAAA="
        )!
        let document = try FlightDocumentReader().read(data: bytes, name: "mission.kmz")
        XCTAssertEqual(document.geometries.filter { $0.kind == "polygon" }.count, 1)
        XCTAssertEqual(document.geometries.filter { $0.kind == "line" }.count, 1)
        XCTAssertEqual(document.geometries.filter { $0.kind == "point" }.count, 2)
        XCTAssertEqual(document.original, bytes)
    }

    func testUnsafeAndInvalidInputsFailClearly() throws {
        for xml in [
            "<!DOCTYPE kml [<!ENTITY a SYSTEM 'file:///etc/passwd'>]><kml>&a;</kml>",
            "<kml><Placemark><Point><coordinates>0,91</coordinates></Point></Placemark></kml>",
            "<kml><Placemark><Point><coordinates>nan,0</coordinates></Point></Placemark></kml>",
        ] {
            XCTAssertThrowsError(try FlightDocumentReader().read(data: Data(xml.utf8), name: "bad.kml"))
        }
        XCTAssertThrowsError(try KMZArchive.documents(Data(repeating: 0, count: 30)))
        let onlyPoints = FlightDocument(
            name: "Points",
            geometries: [.init(name: "p", kind: "point", coordinates: [.init(latitude: 0, longitude: 0)])])
        XCTAssertThrowsError(try FlightComparison(plan: onlyPoints, actual: onlyPoints, tolerance: 20))
    }
}
