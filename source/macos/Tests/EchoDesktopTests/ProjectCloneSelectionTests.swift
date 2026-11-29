import XCTest

@testable import EchoDesktop

final class ProjectCloneSelectionTests: XCTestCase {
    func testSelectedArtifactsIncludeTransitiveDependenciesOnce() {
        var selection = ProjectCloneSelection(
            artifacts: [
                StoredArtifact(
                    path: "mesh", stage: "mesh", bytes: 10, fileCount: 1, runs: [], dependencies: ["fusion"]),
                StoredArtifact(
                    path: "fusion", stage: "fusion", bytes: 20, fileCount: 1, runs: [], dependencies: ["depth"]),
                StoredArtifact(
                    path: "depth", stage: "depth", bytes: 30, fileCount: 1, runs: [], dependencies: ["fusion"]),
                StoredArtifact(path: "texture", stage: "texture", bytes: 40, fileCount: 1, runs: []),
            ], selected: ["mesh"])

        XCTAssertEqual(selection.included, ["mesh", "fusion", "depth"])
        XCTAssertEqual(selection.bytes, 60)

        selection.selected = []
        XCTAssertTrue(selection.included.isEmpty)
        XCTAssertEqual(selection.bytes, 0)
    }
}
