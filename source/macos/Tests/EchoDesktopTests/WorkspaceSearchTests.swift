import XCTest

@testable import EchoDesktop

final class WorkspaceSearchTests: XCTestCase {
    func testSearchCombinesArtefactAndStageWithoutExpandingEveryNameMatch() {
        let catalog = ProjectCatalog(artifacts: [
            ProjectArtifact(id: "left", name: "Central Gully Left"),
            ProjectArtifact(id: "right", name: "Central Gully Right"),
        ])
        let names = WorkspaceSearchResult.matches("gully CENTRAL", in: catalog)
        XCTAssertEqual(names.map(\.id), ["artifact/left", "artifact/right"])
        let stage = WorkspaceSearchResult.matches("matching right", in: catalog)
        XCTAssertEqual(stage.map(\.id), ["stage/right/matching"])
        XCTAssertTrue(WorkspaceSearchResult.matches("  ", in: catalog).isEmpty)
    }

    func testSearchFindsFilterDetailsAndAssets() {
        let filter = ProjectArtifactFilter(id: "view", polygonIds: ["p"])
        let catalog = ProjectCatalog(
            artifacts: [ProjectArtifact(id: "a", name: "Gully", filters: [filter])],
            geoPolygons: [ProjectGeoPolygon(id: "p", name: "Upper wall")],
            terrainLayers: [ProjectTerrainLayer(id: "t", name: "Plateau")],
            demSources: [ProjectDemSource(id: "d", name: "Survey")]
        )
        XCTAssertEqual(WorkspaceSearchResult.matches("wall filter", in: catalog).map(\.id), ["filter/a/view"])
        XCTAssertEqual(WorkspaceSearchResult.matches("polygon wall", in: catalog).map(\.id), ["polygon/p"])
        XCTAssertEqual(WorkspaceSearchResult.matches("plateau", in: catalog).map(\.id), ["terrain/t"])
        XCTAssertEqual(WorkspaceSearchResult.matches("terrain survey", in: catalog).map(\.id), ["dem/d"])
        XCTAssertTrue(WorkspaceSearchResult.matches("unrelated", in: catalog).isEmpty)
    }
}
