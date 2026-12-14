import XCTest

@testable import EchoDesktop

final class ArtifactStorageGroupTests: XCTestCase {
    func testBreakdownCountsSharedArtifactsOnceAndIncludesRemainingStorage() {
        let inventory = ArtifactStorageInventory(
            bytes: 100, runCount: 2,
            artifacts: [
                artifact("fusion-grid", 10), artifact("fusion-chunk", 40), artifact("fusion", 15),
                artifact("cloud", 30, runs: ["one", "two"]),
            ])
        let groups = ArtifactStorageGroup.breakdown(inventory)
        XCTAssertEqual(groups.map(\.title), ["Fusion", "Dense cloud", "Runs & temporary files"])
        XCTAssertEqual(groups.map(\.bytes), [65, 30, 5])
        XCTAssertEqual(groups.first?.items.map(\.bytes), [40, 15, 10])
        XCTAssertEqual(groups.compactMap { $0.matching("") }.count, 2)
    }

    func testSearchMatchesStepStageAndRunAndRecalculatesSize() throws {
        let inventory = ArtifactStorageInventory(
            bytes: 30, runCount: 1,
            artifacts: [
                artifact("match-pair", 20), artifact("matching-feature-image", 10, runs: ["abc123"]),
            ])
        let groups = ArtifactStorageGroup.breakdown(inventory)
        XCTAssertEqual(groups.count, 1)
        let group = try XCTUnwrap(groups.first)
        XCTAssertEqual(group.matching("Matching")?.bytes, 30)
        XCTAssertEqual(group.matching("PAIR")?.bytes, 20)
        XCTAssertEqual(group.matching("ABC")?.bytes, 10)
        XCTAssertNil(group.matching("mesh"))
    }

    private func artifact(_ stage: String, _ bytes: Int64, runs: [String] = []) -> StoredArtifact {
        StoredArtifact(path: "artifacts/\(stage)/id", stage: stage, bytes: bytes, fileCount: 1, runs: runs)
    }
}
