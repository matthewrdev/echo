import AppKit
import EchoMaps
import EchoMobile
import SwiftUI
import XCTest

@testable import EchoDesktop

final class FlightCoverageViewerTests: XCTestCase {
    @MainActor
    func testImportedFlightRoutesRenderAndExportStandardKMZ() async throws {
        let reader = FlightDocumentReader()
        let plan = try reader.read(
            data: Data(
                """
                <kml><Document><Placemark><name>Test planned route</name><LineString><coordinates>151,-33 151.003,-33 151.003,-33.002</coordinates></LineString></Placemark></Document></kml>
                """.utf8), name: "test-plan.kml")
        let actual = try reader.read(
            data: Data(
                """
                <gpx><trk><trkseg><trkpt lat="-32.9999" lon="151"/><trkpt lat="-32.9999" lon="151.003"/><trkpt lat="-33.001" lon="151.003"/></trkseg></trk></gpx>
                """.utf8), name: "test-actual.gpx")
        let scene = FlightMapScene.make(plan: plan, actual: actual, identity: "test")
        XCTAssertEqual(scene.shapes.count, 2, "Both planned and actual routes must reach the map")
        XCTAssertEqual(Set(scene.shapes.map(\.color)).count, 2)
        XCTAssertTrue(scene.shapes.allSatisfy { !$0.closed && $0.coordinates.count == 3 })
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("EchoFlightViewerTest")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let kmz = directory.appendingPathComponent("comparison.kmz")
        try FlightKMLWriter.comparison(plan: plan, actual: actual).write(to: kmz)
        let check = Process()
        check.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        check.arguments = ["-t", kmz.path]
        try check.run()
        check.waitUntilExit()
        XCTAssertEqual(check.terminationStatus, 0)
        print("Flight viewer snapshot: \(directory.path)")
    }
}
