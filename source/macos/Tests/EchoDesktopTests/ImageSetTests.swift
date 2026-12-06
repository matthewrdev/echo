import XCTest

@testable import EchoDesktop

final class ImageSetTests: XCTestCase {
    @MainActor
    func testRemovalKeepsPhotosAndClearsTheRemovedSetSelection() async throws {
        let cli = TestImageSetCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        workspace.selectedSet = "photos"
        try await workspace.removePhotoSet("photos")
        XCTAssertEqual(cli.removals, [["sets", "remove", "photos"]])
        XCTAssertEqual(workspace.selectedSet, "All sets")
        XCTAssertEqual(workspace.photoGroups.map(\.name), ["Ungrouped"])
        XCTAssertEqual(workspace.filteredPhotos.count, 2)
        XCTAssertFalse(workspace.busy)
    }

    @MainActor
    func testFailedRemovalKeepsTheSetSelectionAndReleasesBusyState() async throws {
        let cli = TestImageSetCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        workspace.selectedSet = "photos"
        cli.rejectRemoval = true
        do {
            try await workspace.removePhotoSet("photos")
            XCTFail("Removal should report the lock error.")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("locked"))
        }
        XCTAssertEqual(workspace.selectedSet, "photos")
        XCTAssertEqual(workspace.photoGroups.map(\.name), ["photos"])
        XCTAssertFalse(workspace.busy)
    }

    @MainActor
    func testRenameRefreshesGroupsAndKeepsTheSelectedSet() async throws {
        let cli = TestImageSetCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        workspace.selectedSet = "photos"
        try await workspace.renamePhotoSet("photos", to: " Eagle Rock flight 1 ")
        XCTAssertEqual(cli.renames, [["sets", "rename", "photos", "--name", "Eagle Rock flight 1"]])
        XCTAssertEqual(workspace.selectedSet, "Eagle Rock flight 1")
        XCTAssertEqual(workspace.photoGroups.map(\.name), ["Eagle Rock flight 1"])
        XCTAssertEqual(workspace.filteredPhotos.count, 2)
        XCTAssertFalse(workspace.busy)
    }

    @MainActor
    func testFailedRenamePreservesSelectionAndReleasesBusyState() async throws {
        let cli = TestImageSetCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        workspace.selectedSet = "photos"
        cli.rejectRename = true
        do {
            try await workspace.renamePhotoSet("photos", to: "duplicate")
            XCTFail("The rename must report the error to its dialog.")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("already exists"))
        }
        XCTAssertEqual(workspace.selectedSet, "photos")
        XCTAssertEqual(workspace.photoGroups.map(\.name), ["photos"])
        XCTAssertFalse(workspace.busy)
    }

    @MainActor
    private func workspace(cli: CLIClient) throws -> WorkspaceViewModel {
        let domain = "echo-image-set-tests-\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        addTeardownBlock { defaults.removePersistentDomain(forName: domain) }
        return WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "/tmp/echo-image-set-test.echo",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
    }
}
