import Foundation
import XCTest

@testable import EchoDesktop

final class DefaultsResetTests: XCTestCase {
    @MainActor
    func testResetUsesEngineDefaultsAcrossArtefactsAndRefreshesTheEditor() async throws {
        let cli = TestDefaultsResetCLIClient()
        let model = try workspace(cli: cli)
        await model.reload()
        model.selectedArtifactID = "detail"
        model.photoTrimmingOptions.horizontalPercent = 23
        XCTAssertEqual(model.processingSettings?.processingKind, .lod)
        var refreshed: ProcessingSettings?

        model.resetProcessingSettings { refreshed = $0 }
        for _ in 0..<100 where model.status != "Processing settings reset to defaults." {
            try await Task.sleep(for: .milliseconds(10))
        }

        XCTAssertNil(model.errorMessage)
        XCTAssertEqual(refreshed?.featureWidth, 1777)
        XCTAssertEqual(refreshed?.processingKind, .model)
        XCTAssertEqual(model.processingSettings?.featureWidth, 1777)
        XCTAssertEqual(model.selectedArtifactID, "detail")
        XCTAssertTrue(model.projectCatalog.artifacts.allSatisfy { $0.settings == nil })
        XCTAssertEqual(model.photoTrimmingOptions, PhotoTrimmingOptions())
        let requests = await cli.requests
        XCTAssertTrue(requests.contains(["--project", model.root, "config", "reset"]))
    }

    @MainActor
    func testFailedResetKeepsExistingSettingsAndDoesNotReplaceTheDraft() async throws {
        let model = try workspace(cli: TestDefaultsResetCLIClient(fails: true))
        await model.reload()
        model.photoTrimmingOptions.horizontalPercent = 23
        var refreshed = false
        model.resetProcessingSettings { _ in refreshed = true }
        for _ in 0..<100 where model.errorMessage == nil { try await Task.sleep(for: .milliseconds(10)) }

        XCTAssertEqual(model.errorMessage, "Reset failed")
        XCTAssertFalse(refreshed)
        XCTAssertEqual(model.processingSettings?.featureWidth, 1000)
        XCTAssertEqual(model.photoTrimmingOptions.horizontalPercent, 23)
    }

    @MainActor
    private func workspace(cli: CLIClient) throws -> WorkspaceViewModel {
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        addTeardownBlock { defaults.removePersistentDomain(forName: suite) }
        return WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "/tmp/echo-defaults-test",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
    }
}
