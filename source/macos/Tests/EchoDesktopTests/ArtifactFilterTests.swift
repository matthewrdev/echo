import Foundation
import XCTest

@testable import EchoDesktop

final class ArtifactFilterTests: XCTestCase {
    func testOlderCatalogueDecodesWithNoFiltersOrDems() throws {
        let bytes = Data(
            #"{"artifacts":[{"id":"default","name":"Default","metadata":{}}],"geoPolygons":[],"terrainLayers":[]}"#.utf8
        )
        let catalog = try JSONDecoder().decode(ProjectCatalog.self, from: bytes)
        XCTAssertNil(catalog.demSources)
        XCTAssertNil(catalog.artifacts[0].filters)
        XCTAssertNil(catalog.artifacts[0].filterInputImageIds)
    }

    func testFilterAndDemContractRoundTrips() throws {
        let filter = ProjectArtifactFilter(
            kind: "dem", polygonIds: ["area"], demSourceId: "dem", cameraHeightOffsetMetres: -30)
        let source = ProjectDemSource(
            id: "dem", name: "Survey", source: "/tmp/survey.tif", verticalDatum: "AHD", providerId: "elvis")
        let catalog = ProjectCatalog(
            artifacts: [ProjectArtifact(id: "default", filters: [filter])], demSources: [source])
        let restored = try JSONDecoder().decode(ProjectCatalog.self, from: JSONEncoder().encode(catalog))
        XCTAssertEqual(restored.artifacts[0].filters?.first?.cameraHeightOffsetMetres, -30)
        XCTAssertEqual(restored.artifacts[0].filters?.first?.polygonIds, ["area"])
        XCTAssertEqual(restored.demSources?.first?.verticalDatum, "AHD")
    }

    func testSavedFilteredRunComparesOriginalInputsAndDetectsFilterChanges() throws {
        let bytes = Data(
            #"{"id":"project","name":"Project","revision":1,"images":[{"id":"image","name":"image.jpg","source":"source.jpg","preview":"","width":320,"height":180,"camera":"DJI","focalPixels":200,"enabled":true,"sets":["flight"],"metadata":{}}],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                .utf8)
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        project.catalog = ProjectCatalog(artifacts: [
            ProjectArtifact(id: "default", filters: [ProjectArtifactFilter(kind: "imageSet", imageSets: ["flight"])])
        ])
        var saved = project.selectingArtifact("default")
        saved.catalog.artifacts[0].filterInputImageIds = ["image"]
        saved.images[0].enabled = false
        XCTAssertNil(ProcessingImpact().firstChangedStage(from: saved, to: project.selectingArtifact("default")))
        project.catalog.artifacts[0].filters?[0].imageSets = ["other"]
        XCTAssertEqual(
            ProcessingImpact().firstChangedStage(from: saved, to: project.selectingArtifact("default")), .features)
        project.catalog = saved.catalog
        project.images[0].enabled = false
        XCTAssertEqual(
            ProcessingImpact().firstChangedStage(from: saved, to: project.selectingArtifact("default")), .features)
    }

    func testExclusionPreviewMatchesScopeAndBuffer() throws {
        let bytes = Data(
            #"{"id":"image","name":"test.jpg","source":"test.jpg","preview":"","width":100,"height":100,"camera":"DJI","focalPixels":100,"enabled":true,"sets":["flight"],"metadata":{},"gps":{"latitude":0.00797,"longitude":0.0005}}"#
                .utf8)
        let photo = try JSONDecoder().decode(Photo.self, from: bytes)
        let polygon = ProjectGeoPolygon(
            id: "area",
            vertices: [
                GpsPolygonVertex(latitude: 0.008, longitude: 0),
                GpsPolygonVertex(latitude: 0.009, longitude: 0),
                GpsPolygonVertex(latitude: 0.009, longitude: 0.001),
                GpsPolygonVertex(latitude: 0.008, longitude: 0.001),
            ])
        var filter = ProjectArtifactFilter(kind: "excludeArea", polygonIds: ["area"], imageSets: ["flight"])
        func preview() -> AreaExclusionPreview {
            AreaExclusionPreview(filter: filter, polygons: [polygon], photos: [photo])
        }
        XCTAssertEqual(preview().excluded, 0)
        filter.bufferMetres = 5
        XCTAssertEqual(preview().excluded, 1)
        filter.imageSets = ["other"]
        XCTAssertEqual(preview().total, 0)
    }

    func testDemPresetsHaveBroadCoverageAndExplainAccess() {
        let sources = TerrainSourceCatalog.sources.filter { $0.kind == .elevation }
        XCTAssertGreaterThanOrEqual(sources.count, 26)
        XCTAssertTrue(sources.allSatisfy { !($0.accessNotes ?? "").isEmpty })
        XCTAssertTrue(sources.contains { $0.id == "elvis" })
        XCTAssertTrue(sources.contains { $0.id == "cop30" })
        XCTAssertTrue(sources.contains { $0.id == "linz-dem" })
        XCTAssertTrue(sources.contains { $0.id == "canada-mrdem" })
        XCTAssertTrue(sources.contains { $0.id == "finland-2m" })
    }
}
