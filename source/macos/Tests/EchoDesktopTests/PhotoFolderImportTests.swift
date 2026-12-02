import Foundation
import XCTest

@testable import EchoDesktop

final class PhotoFolderImportTests: XCTestCase {
    func testRequestsAcceptOnlyLocalFoldersAndDeduplicateThem() throws {
        let folder = try temporaryFolder()
        let request = try PhotoFolderImportRequest(
            directories: [folder, folder], projectRoot: "/tmp/project.echo", projectName: "Project")
        XCTAssertEqual(request.entries.count, 1)
        XCTAssertEqual(request.entries[0].setName, folder.lastPathComponent)
        let file = folder.appendingPathComponent("photo.jpg")
        try Data().write(to: file)
        XCTAssertThrowsError(try PhotoFolderImportRequest(directories: [file], projectRoot: "", projectName: ""))
        XCTAssertThrowsError(
            try PhotoFolderImportRequest(
                directories: [URL(string: "https://example.com/photos")!], projectRoot: "", projectName: ""))
        XCTAssertThrowsError(try PhotoFolderImportRequest(directories: [], projectRoot: "", projectName: ""))
    }

    @MainActor
    func testConfirmedFoldersUseReviewedProjectAndSetNamesAndReturnImportedImages() async throws {
        let folder = try temporaryFolder()
        let second = folder.appendingPathComponent("Second")
        try FileManager.default.createDirectory(at: second, withIntermediateDirectories: true)
        let cli = TestPhotoFolderCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        var request = try PhotoFolderImportRequest(
            directories: [folder, second], projectRoot: workspace.root, projectName: "Folder project")
        request.entries[0].setName = "North face"
        request.entries[1].setName = "South face"
        let before = await cli.imports
        XCTAssertTrue(before.isEmpty, "Preparing a drop for confirmation must not import anything")
        let wrongProject = try PhotoFolderImportRequest(
            directories: [folder], projectRoot: "/tmp/different.echo", projectName: "Different")
        workspace.importPhotoFolders(wrongProject)
        XCTAssertFalse(workspace.busy, "A reviewed drop cannot import into a different active project")
        var imported: [String] = []
        workspace.importPhotoFolders(request) { imported = $0 }
        for _ in 0..<100 where workspace.busy { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertNil(workspace.errorMessage)
        XCTAssertFalse(workspace.importingPhotos)
        XCTAssertEqual(imported, ["image-0", "image-1"])
        let commands = await cli.imports
        XCTAssertEqual(commands.map { $0[4] }, ["North face", "South face"])
        XCTAssertEqual(commands.map { $0[2] }, request.entries.map { $0.directory.path })
        XCTAssertEqual(workspace.photoImportProgress?.fractionCompleted, 1)
    }

    @MainActor
    func testFailedImportDoesNotReportSuccessAndSetCreationUsesChosenImages() async throws {
        let folder = try temporaryFolder()
        let cli = TestPhotoFolderCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        await cli.fail(on: folder.lastPathComponent)
        let request = try PhotoFolderImportRequest(
            directories: [folder], projectRoot: workspace.root, projectName: "Folder project")
        var completed = false
        workspace.importPhotoFolders(request) { _ in completed = true }
        for _ in 0..<100 where workspace.busy { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertFalse(completed)
        XCTAssertFalse(workspace.importingPhotos)
        XCTAssertNotNil(workspace.errorMessage)
        workspace.createPhotoSet(name: "  Selected views  ", imageIDs: ["image-0", "image-0"]) { completed = true }
        for _ in 0..<100 where workspace.busy { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(completed)
        XCTAssertNil(workspace.errorMessage)
        let assignments = await cli.assignments
        XCTAssertEqual(assignments, [["sets", "assign", "image-0", "--set", "Selected views"]])
    }

    private func temporaryFolder() throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("echo-photo-folders-\(UUID())")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: folder) }
        return folder
    }

    @MainActor
    private func workspace(cli: CLIClient) throws -> WorkspaceViewModel {
        let domain = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        addTeardownBlock { defaults.removePersistentDomain(forName: domain) }
        return WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "/tmp/folder-project.echo",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
    }
}
