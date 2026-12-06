import MapKit
import XCTest

@testable import EchoDesktop

final class ProjectPolygonGeometryTests: XCTestCase {
    private let geometry = ProjectPolygonGeometry()

    func testFocusPrefersEditedBoundaryThenSavedAreaThenLocatedPhotos() throws {
        let project = try project()
        let context = ProjectPolygonMapContext(project: project, catalog: ProjectCatalog(), artifactID: "default")
        let area = GpsPolygon(mode: .include, vertices: boundary(latitude: -33))
        let edited = ProjectGeoPolygon(vertices: boundary(latitude: -34))
        XCTAssertEqual(geometry.focus(polygon: edited, areas: [area], cameras: context.cameras), edited.vertices)
        let unfinished = ProjectGeoPolygon(
            vertices: Array(repeating: GpsPolygonVertex(latitude: 0, longitude: 0), count: 3))
        XCTAssertEqual(geometry.focus(polygon: unfinished, areas: [area], cameras: context.cameras), area.vertices)
        let photoFocus = geometry.focus(polygon: nil, areas: [], cameras: context.cameras)
        XCTAssertEqual(photoFocus.first, GpsPolygonVertex(latitude: -33.8, longitude: 151.2))
        XCTAssertTrue(geometry.focus(polygon: nil, areas: [], cameras: []).isEmpty)
    }

    func testStartingAnEmptyPolygonRetainsTheProjectsSavedFocalArea() throws {
        var project = try project()
        let area = GpsPolygon(mode: .include, vertices: boundary(latitude: -33))
        project.settings.gpsPolygons = [area]
        var catalog = ProjectCatalog()
        catalog.geoPolygons = [ProjectGeoPolygon()]
        let context = ProjectPolygonMapContext(project: project, catalog: catalog, artifactID: "default")
        XCTAssertEqual(context.areas, [area])
    }

    func testFocusUsesEnabledArtifactFiltersBeforeOtherCatalogAreas() throws {
        var catalog = ProjectCatalog()
        let focal = ProjectGeoPolygon(vertices: boundary(latitude: -33))
        let other = ProjectGeoPolygon(vertices: boundary(latitude: -40))
        catalog.geoPolygons = [focal, other]
        catalog.artifacts[0].filters = [
            ProjectArtifactFilter(polygonIds: [focal.id]),
            ProjectArtifactFilter(enabled: false, polygonIds: [other.id]),
        ]
        let context = ProjectPolygonMapContext(project: try project(), catalog: catalog, artifactID: "default")
        XCTAssertEqual(context.areas.map(\.id), [focal.id])
    }

    func testInvalidBoundariesAreRejectedAndDatelineAreasRemainLocal() throws {
        XCTAssertFalse(geometry.isValid([]))
        XCTAssertFalse(geometry.isValid(Array(repeating: GpsPolygonVertex(latitude: 0, longitude: 0), count: 3)))
        XCTAssertFalse(geometry.isValid([0.0, 1, 2].map { GpsPolygonVertex(latitude: $0, longitude: $0) }))
        var invalid = boundary(latitude: -33)
        invalid[0].latitude = .nan
        XCTAssertFalse(geometry.isValid(invalid))
        let dateline = [
            GpsPolygonVertex(latitude: -16, longitude: 179.99),
            GpsPolygonVertex(latitude: -16, longitude: -179.99),
            GpsPolygonVertex(latitude: -16.01, longitude: -179.99),
        ]
        XCTAssertTrue(geometry.isValid(dateline))
        let rect = try XCTUnwrap(geometry.mapRect(dateline))
        XCTAssertLessThan(rect.width, MKMapRect.world.width / 1000)
        XCTAssertGreaterThan(rect.width, 0)
        XCTAssertNil(geometry.mapRect([]))
    }

    @MainActor
    func testDrawingPreservesMapPanUntilFitIsRequested() throws {
        let coordinator = PhotoMapCoordinator(selection: { _ in })
        let map = MKMapView(frame: CGRect(x: 0, y: 0, width: 640, height: 400))
        let vertices = boundary(latitude: -33)
        coordinator.updateFocus(map: map, vertices: vertices, identity: "area:0")
        XCTAssertTrue(map.visibleMapRect.contains(MKMapPoint(vertices[0].coordinate)))
        map.setCenter(CLLocationCoordinate2D(latitude: -35, longitude: 149), animated: false)
        let panned = map.centerCoordinate
        coordinator.updateFocus(map: map, vertices: boundary(latitude: -34), identity: "area:0")
        XCTAssertEqual(map.centerCoordinate.latitude, panned.latitude, accuracy: 0.00001)
        XCTAssertEqual(map.centerCoordinate.longitude, panned.longitude, accuracy: 0.00001)
        coordinator.updateFocus(map: map, vertices: vertices, identity: "area:1")
        XCTAssertTrue(map.visibleMapRect.contains(MKMapPoint(vertices[0].coordinate)))
    }

    private func boundary(latitude: Double) -> [GpsPolygonVertex] {
        [
            GpsPolygonVertex(latitude: latitude, longitude: 151),
            GpsPolygonVertex(latitude: latitude, longitude: 151.001),
            GpsPolygonVertex(latitude: latitude + 0.001, longitude: 151.001),
        ]
    }

    private func project() throws -> ProjectData {
        try JSONDecoder().decode(
            ProjectData.self,
            from: Data(
                #"{"id":"project","name":"Project","revision":1,"images":[{"id":"image","name":"image.jpg","source":"source.jpg","preview":"","width":320,"height":180,"camera":"DJI","focalPixels":200,"enabled":true,"gps":{"latitude":-33.8,"longitude":151.2,"altitude":100},"sets":[],"metadata":{}}],"settings":{},"hints":[]}"#
                    .utf8))
    }
}
