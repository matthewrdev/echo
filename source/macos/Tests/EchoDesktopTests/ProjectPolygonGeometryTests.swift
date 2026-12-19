import EchoMaps
import MapKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class ProjectPolygonGeometryTests: XCTestCase {
    private let geometry = ProjectPolygonGeometry()

    @MainActor
    func testPolygonWindowOpensRequestedAreaAndRefocusesWithoutReplacingDraft() throws {
        try WindowedTests.requireOptIn()
        let application = NSApplication.shared
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let maps = MapboxSettings(defaults: defaults, environment: [:])
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: TestPipelineGroupCLIClient()), project: "/tmp/echo-polygon-test.echo",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
        var project = try project()
        let first = ProjectGeoPolygon(name: "First", vertices: boundary(latitude: -33))
        let second = ProjectGeoPolygon(name: "Second", vertices: boundary(latitude: -34))
        project.catalog = ProjectCatalog(geoPolygons: [first, second])
        workspace.inspection = Inspection(
            projectRoot: workspace.root, project: project, run: nil, reconstruction: nil, cloud: nil)
        let editor = ProjectPolygonWindow()
        defer { editor.close() }
        editor.open(workspace: workspace, maps: maps, polygonID: second.id)
        let window = try XCTUnwrap(application.windows.first { $0.delegate === editor })
        XCTAssertTrue(window.isMovable)
        XCTAssertTrue(window.styleMask.contains(.resizable))
        XCTAssertEqual(editor.selectedPolygonID, second.id)
        editor.draft.geoPolygons[1].name = "Edited"
        editor.open(workspace: workspace, maps: maps, polygonID: first.id)
        XCTAssertEqual(editor.selectedPolygonID, first.id)
        XCTAssertEqual(editor.draft.geoPolygons[1].name, "Edited")
        let request = editor.focusRequest
        editor.open(workspace: workspace, maps: maps, polygonID: first.id)
        XCTAssertGreaterThan(editor.focusRequest, request)
        XCTAssertTrue(window.isVisible)
        editor.close()
        editor.open(workspace: workspace, maps: maps)
        XCTAssertEqual(editor.selectedPolygonID, first.id)
        XCTAssertEqual(editor.draft.geoPolygons[1].name, "Second")
    }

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
    func testDrawingRetainsMapIdentityUntilFitIsRequested() {
        let initial = NativePhotoMap(
            cameras: [], identity: "project", satellite: true,
            selected: .constant(nil), focusVertices: boundary(latitude: -33), focusIdentity: "area:0"
        ).scene
        let edited = NativePhotoMap(
            cameras: [], identity: "project", satellite: true,
            selected: .constant(nil), focusVertices: boundary(latitude: -34), focusIdentity: "area:0"
        ).scene
        XCTAssertEqual(initial.identity, edited.identity)
        XCTAssertNotEqual(initial.focus.map(\.latitude), edited.focus.map(\.latitude))
        let refitted = NativePhotoMap(
            cameras: [], identity: "project", satellite: true,
            selected: .constant(nil), focusVertices: boundary(latitude: -33), focusIdentity: "area:1"
        ).scene
        XCTAssertNotEqual(initial.identity, refitted.identity)
        XCTAssertEqual(initial.focus.map(\.latitude), refitted.focus.map(\.latitude))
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
                #"{"id":"project","name":"Project","revision":1,"images":[{"id":"image","name":"image.jpg","source":"source.jpg","preview":"","width":320,"height":180,"camera":"DJI","focalPixels":200,"enabled":true,"gps":{"latitude":-33.8,"longitude":151.2,"altitude":100},"sets":[],"metadata":{}}],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                    .utf8))
    }
}
