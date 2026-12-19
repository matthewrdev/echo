import Foundation
import XCTest

@testable import EchoDesktop

final class ArtifactHistoryTests: XCTestCase {
    @MainActor
    func testEachArtefactShowsOnlyItsOutputsAndHistoryAndUnprocessedArtefactsAreEmpty() async throws {
        let cli = TestArtifactHistoryCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        XCTAssertEqual(workspace.displayedRun?.id, "default-latest")
        XCTAssertEqual(workspace.inspection?.run?.id, "default-latest")
        XCTAssertEqual(workspace.displayedRun?.artifacts["cloud"], "artifacts/cloud/default")
        XCTAssertNil(workspace.displayedRun?.artifacts["texture"])
        XCTAssertEqual(workspace.artifactRuns.map(\.id), ["default-latest", "default-old"])
        _ = try await workspace.measureVolume()
        XCTAssertEqual(cli.measuredRun, "default-old", "Volume measures the retained mesh's producing run")
        XCTAssertEqual(cli.measuredSurface, "model", "Measurement defaults explicitly to the visible model")
        let hull = try await workspace.measureVolume(surface: .hull)
        XCTAssertEqual(cli.measuredRun, "default-old", "Hull selection keeps the retained mesh's producing run")
        XCTAssertEqual(cli.measuredSurface, "hull")
        XCTAssertEqual(hull.surfaceKind, .hull)
        XCTAssertEqual(hull.sourceArtifact, "artifacts/mesh/default/hull.json")
        cli.hullAvailable = false
        do {
            _ = try await workspace.measureVolume(surface: .hull)
            XCTFail("A missing hull must report an error")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("no retained measurement hull"))
        }
        XCTAssertEqual(cli.measuredSurface, "hull", "A missing hull never falls back to a different surface")

        workspace.selectedArtifactID = "cliff"
        XCTAssertNil(workspace.displayedRun, "Changing artefacts clears the previous output immediately")
        XCTAssertNil(workspace.inspection?.run)
        await workspace.reload()
        XCTAssertEqual(workspace.displayedRun?.id, "cliff-latest")
        XCTAssertEqual(workspace.displayedRun?.artifacts["texture"], "artifacts/texture/cliff")
        XCTAssertNil(
            workspace.displayedRun?.artifacts["cloud"], "Compatible outputs still belong to their producing artefact")
        XCTAssertEqual(workspace.artifactRuns.map(\.id), ["cliff-latest"])

        workspace.selectedArtifactID = "unprocessed"
        await workspace.reload()
        XCTAssertNil(workspace.displayedRun)
        XCTAssertNil(workspace.inspection?.run)
        XCTAssertNil(workspace.geographicRun)
        XCTAssertTrue(workspace.artifactRuns.isEmpty)
        XCTAssertEqual(workspace.stageStatus(.texture).rawValue, "Not processed")

        workspace.selectedRun = "default-old"
        await workspace.reload()
        XCTAssertEqual(workspace.displayedRun?.id, "default-old", "Explicit historical views remain available")
        XCTAssertEqual(workspace.displayedRun?.artifacts["cloud"], "artifacts/cloud/default")
        XCTAssertTrue(workspace.retainedStages.isEmpty)
    }

    @MainActor
    func testActiveJobRemainsVisibleWhileItsOutputsStayWithItsArtefact() async throws {
        let cli = TestArtifactHistoryCLIClient()
        cli.latestStatus = "running"
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        XCTAssertEqual(workspace.workingRun?.id, "cliff-latest")
        XCTAssertEqual(workspace.displayedRun?.id, "default-latest")
        XCTAssertNil(workspace.displayedRun?.artifacts["texture"])
        XCTAssertFalse(workspace.canEdit)
    }

    @MainActor
    func testTransientRunReadFailureDoesNotCacheIncompleteHistory() async throws {
        let cli = TestArtifactHistoryCLIClient()
        let workspace = try workspace(cli: cli)
        cli.unavailableRun = "default-old"
        await workspace.reload()
        XCTAssertEqual(workspace.artifactRuns.map(\.id), ["default-latest"])
        XCTAssertNil(workspace.displayedRun?.artifacts["mesh"])
        cli.unavailableRun = nil
        await workspace.reload()
        XCTAssertEqual(workspace.artifactRuns.map(\.id), ["default-latest", "default-old"])
        XCTAssertEqual(workspace.displayedRun?.artifacts["mesh"], "artifacts/mesh/default")
    }

    @MainActor
    func testChangingArtefactDuringRefreshDiscardsTheOldResponse() async throws {
        let cli = TestArtifactHistoryCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        cli.delayLatest = true
        let refresh = Task { await workspace.reload() }
        try await Task.sleep(for: .milliseconds(10))
        workspace.selectedArtifactID = "cliff"
        await refresh.value
        for _ in 0..<100 where workspace.displayedRun?.id != "cliff-latest" {
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertEqual(workspace.displayedRun?.id, "cliff-latest")
        XCTAssertEqual(workspace.inspection?.run?.artifactID, "cliff")
        XCTAssertEqual(workspace.artifactRuns.map(\.id), ["cliff-latest"])
    }

    @MainActor
    private func workspace(cli: CLIClient) throws -> WorkspaceViewModel {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("echo-artifact-history-\(UUID())")
        let domain = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        addTeardownBlock {
            defaults.removePersistentDomain(forName: domain)
            try? FileManager.default.removeItem(at: root)
        }
        for artifact in ["features/shared", "cloud/default", "mesh/default", "texture/cliff"] {
            let directory = root.appendingPathComponent("artifacts/" + artifact)
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try Data("{}".utf8).write(to: directory.appendingPathComponent("manifest.json"))
        }
        return WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: root.path,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
    }
}
