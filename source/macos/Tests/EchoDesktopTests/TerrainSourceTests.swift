import XCTest

@testable import EchoDesktop

final class TerrainSourceTests: XCTestCase {
    func testProviderSearchMatchesWordsAcrossNamesRegionsAndAccessTypes() {
        let source = TerrainSource(
            id: "survey", name: "Élévation Survey", kind: .elevation, region: "New Zealand",
            source: "", verticalDatum: "NZVD2016", attribution: "Survey team", informationURL: "",
            accessNotes: "LiDAR terrain data")
        for query in ["", "  \n ", "ELEVATION", "zealand survey", "new download", "lidar NZVD2016"] {
            XCTAssertTrue(source.matchesSearch(query), query)
        }
        XCTAssertFalse(source.matchesSearch("online"))
        XCTAssertFalse(source.matchesSearch("survey australia"))
        var online = source
        online.source = "https://example.com/ImageServer"
        XCTAssertTrue(online.matchesSearch("survey online"))
        XCTAssertFalse(online.matchesSearch("download"))
    }

    @MainActor
    func testCustomSourcesPersistWithoutChangingBuiltInCatalog() throws {
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsTerrainSourceStore(defaults: defaults)
        let library = TerrainSourceLibrary(store: store)
        let source = TerrainSource(
            id: "custom", name: "Survey DEM", kind: .elevation, region: "Local", source: "/tmp/survey.tif",
            verticalDatum: "AHD", attribution: "Survey team", informationURL: "")

        try library.save(source)
        let restored = TerrainSourceLibrary(store: store)
        XCTAssertEqual(restored.custom.first?.source, source.source)
        XCTAssertEqual(restored.custom.first?.verticalDatum, "AHD")
        XCTAssertEqual(restored.sources.count, TerrainSourceCatalog.sources.count + 1)
        try restored.remove(source)
        XCTAssertTrue(store.load().isEmpty)
        XCTAssertEqual(restored.sources.count, TerrainSourceCatalog.sources.count)
    }

    func testCatalogSeparatesNumericElevationSourcesFromImageryAndMarksOnlineAccess() {
        let sources = TerrainSourceCatalog.sources
        XCTAssertEqual(Set(sources.map(\.id)).count, sources.count)
        XCTAssertGreaterThanOrEqual(sources.filter { $0.kind == .elevation }.count, 10)
        XCTAssertGreaterThanOrEqual(sources.filter { $0.kind == .imagery }.count, 6)
        XCTAssertTrue(
            sources.filter { $0.kind == .elevation && $0.isOnline }.allSatisfy { $0.source.hasSuffix("/ImageServer") })
        XCTAssertTrue(sources.allSatisfy { URL(string: $0.informationURL)?.scheme == "https" })
    }

    func testTerrainRequestPinsSavedRunAndPreservesDatumOffsetAndExtent() throws {
        let bounds = TerrainBounds(west: 150, south: -34, east: 150.01, north: -33.99)
        let request = TerrainStitchRequest(
            elevation: "/tmp/dem.tif", imagery: "/tmp/rgb.tif", verticalDatum: "AHD",
            walls: [
                TerrainWallRunInput(
                    project: "/tmp/source.echo", run: "saved-run", heightOffsetMetres: -25, name: "Cliff")
            ],
            gridLongEdge: 512, terrainTextureSize: 2048, maxSeamErrorMetres: 5, attribution: "Survey team",
            bounds: bounds)
        let encoded = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(request)) as? [String: Any])
        let walls = try XCTUnwrap(encoded["walls"] as? [[String: Any]])
        XCTAssertEqual(walls.first?["run"] as? String, "saved-run")
        XCTAssertEqual(walls.first?["heightOffsetMetres"] as? Double, -25)
        XCTAssertEqual(encoded["verticalDatum"] as? String, "AHD")
        XCTAssertTrue(bounds.isValid)
        XCTAssertFalse(TerrainBounds(west: 0, south: 0, east: 1, north: 1).isValid)
    }
}
