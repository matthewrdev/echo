import XCTest

@testable import EchoDesktop

final class RegionExclusionTests: XCTestCase {
    func testRangeExcludesOnlyVisiblePhotosAndPreservesOtherFilterInputs() {
        let all = ["a", "hidden", "b", "c", "d"]
        let tiles = ["a", "b", "c"].map { PhotoTileIdentifier(group: "ridge", photoID: $0) }
        var selection = PhotoGridSelection()
        selection.select(tiles[2])
        selection.extend(to: tiles[0], in: tiles)

        var artifact = ProjectArtifact(id: "ridge", filters: [ProjectArtifactFilter(kind: "excludeArea")])
        artifact.excludeImages(selection.ids, projectIDs: all)

        XCTAssertEqual(artifact.imageIds, ["hidden", "d"])
        XCTAssertEqual(artifact.filters?.first?.kind, "excludeArea")
    }

    func testExclusionKeepsPreviouslyExcludedPhotosOutAndClearsCachedInputs() {
        var artifact = ProjectArtifact(imageIds: ["b", "d"], filterInputImageIds: ["b", "d"])
        artifact.excludeImages(["b"], projectIDs: ["a", "b", "c", "d"])

        XCTAssertEqual(artifact.imageIds, ["d"])
        XCTAssertNil(artifact.filterInputImageIds)
    }
}
