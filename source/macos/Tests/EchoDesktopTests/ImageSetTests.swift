import EchoDrone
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
    func testDroneReviewAddsOnlyIncludedPhotosToOpenProjectAndSupportsRetry() async throws {
        let cli = TestDroneImportCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        let project = try XCTUnwrap(workspace.inspection?.project)
        let target = DroneImportTarget(root: workspace.root, projectID: project.id, name: project.name)
        let reader = DroneSourceReader()
        let store = WirelessDroneDownloadStore(
            files: .default, root: FileManager.default.temporaryDirectory, reader: reader)
        let directory = try store.create()
        defer { try? store.remove(directory) }
        for index in 1...4 {
            try Data([UInt8(index)]).write(to: directory.appendingPathComponent("DCIM/\(index).jpg"))
        }
        let source = try store.source(in: directory)
        let model = DroneImportViewModel(
            service: DroneImportService(cli: cli, reader: reader, grouping: DroneImportGrouping()))
        await model.scan(source, intoProject: true)
        let photos = model.photos
        XCTAssertEqual(model.pendingPhotos.count, 4)
        guard photos.count == 4 else { return XCTFail("Missing drone photos") }
        model.selection = [photos[0].id]
        model.setSelectionExcluded(true)
        model.selection = [photos[1].id]
        model.assignSelection(to: nil)
        model.selection = [photos[2].id]
        model.rename(model.addGroup(), to: "  Ridge  ")

        let stale = DroneImportTarget(root: target.root, projectID: "other", name: target.name)
        await model.addPhotos(from: source, to: stale, workspace: workspace)
        XCTAssertTrue(cli.imports.isEmpty)
        cli.rejectImport = true
        await model.addPhotos(from: source, to: target, workspace: workspace)
        XCTAssertFalse(workspace.busy)
        XCTAssertFalse(model.finished)
        XCTAssertFalse(FileManager.default.fileExists(atPath: try XCTUnwrap(cli.manifest).path))

        cli.rejectImport = false
        await model.addPhotos(from: source, to: target, workspace: workspace)
        XCTAssertTrue(model.finished)
        XCTAssertEqual(cli.imports, [target.root, target.root])
        XCTAssertEqual(
            cli.entries,
            [
                ["path": photos[2].id.path, "set": "Ridge"],
                ["path": photos[3].id.path, "set": "Drone photos"],
            ])
        XCTAssertEqual(model.message, "1 imported · 1 already present")
        XCTAssertEqual(try reader.scan(source).photos.count, 4)
        XCTAssertFalse(workspace.importingPhotos)

        await model.scan(source, intoProject: true)
        try store.remove(directory)
        await model.addPhotos(from: source, to: target, workspace: workspace)
        XCTAssertFalse(model.finished)
        XCTAssertEqual(cli.imports.count, 2)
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
