import Foundation
import XCTest

@testable import EchoDesktop

final class NewProjectTests: XCTestCase {
    func testNamesStayInsideDestinationAndExistingFoldersArePreserved() throws {
        let folder = try temporaryFolder()
        let request = NewProjectRequest()
        XCTAssertEqual(
            try request.destination(name: "  North face  ", directory: folder).lastPathComponent, "North face.echo")
        XCTAssertEqual(try request.destination(name: "North.echo", directory: folder).lastPathComponent, "North.echo")
        for name in ["", "  ", ".", "..", "../escape", "a/b", "a:b", ".echo", "\0"] {
            XCTAssertThrowsError(try request.destination(name: name, directory: folder), name)
        }
        let occupied = folder.appendingPathComponent("Existing.echo")
        try FileManager.default.createDirectory(at: occupied, withIntermediateDirectories: true)
        XCTAssertThrowsError(try request.destination(name: "Existing", directory: folder))
        XCTAssertTrue(FileManager.default.fileExists(atPath: occupied.path))
        XCTAssertThrowsError(try request.destination(name: "New", directory: folder.appendingPathComponent("Missing")))
    }

    func testDroppedFoldersAreValidatedAndCannotContainTheNewProject() throws {
        let folder = try temporaryFolder()
        let request = try NewProjectRequest(directories: [folder, folder])
        XCTAssertEqual(request.photoFolders.count, 1)
        XCTAssertEqual(request.suggestedName, folder.lastPathComponent)
        XCTAssertThrowsError(try request.destination(name: "New", directory: folder))
        let file = folder.appendingPathComponent("image.jpg")
        try Data().write(to: file)
        XCTAssertThrowsError(try NewProjectRequest(directories: [file]))
        XCTAssertThrowsError(try NewProjectRequest(directories: []))
    }

    @MainActor
    func testQuickStartLocationPersistsAndCanBeCleared() throws {
        let defaults = try isolatedDefaults()
        let locations = FileDialogLocations(defaults: defaults)
        let workspace = workspace(cli: TestNewProjectCLIClient(), defaults: defaults)
        let folder = try temporaryFolder()
        workspace.setQuickStartDirectory(folder)
        XCTAssertEqual(locations.quickStartDirectory, folder)
        let reopened = self.workspace(cli: TestNewProjectCLIClient(), defaults: defaults)
        XCTAssertEqual(reopened.quickStartDirectory, folder)
        reopened.setQuickStartDirectory(nil)
        XCTAssertNil(locations.quickStartDirectory)
    }

    @MainActor
    func testDropWaitsForCreationThenImportsIntoTheNewProject() async throws {
        let photos = try temporaryFolder()
        let destination = try temporaryFolder()
        let cli = TestNewProjectCLIClient()
        let workspace = workspace(cli: cli, defaults: try isolatedDefaults())
        XCTAssertTrue(workspace.startProjectFromDrop([photos]))
        let request = try XCTUnwrap(workspace.newProjectRequest)
        let before = await cli.requests
        XCTAssertTrue(before.isEmpty)
        try workspace.createProject(request, name: "New cliff", at: destination)
        await waitForCreation(workspace)
        XCTAssertNil(workspace.errorMessage)
        XCTAssertNil(workspace.newProjectRequest)
        XCTAssertNotNil(workspace.inspection)
        XCTAssertEqual(workspace.root, destination.appendingPathComponent("New cliff.echo").path)
        let commands = await cli.requests
        XCTAssertEqual(commands[0], ["project", "init", workspace.root, "--name", "New cliff"])
        XCTAssertEqual(
            commands[1],
            [
                "--project", workspace.root, "images", "import", request.photoFolders[0].path, "--set",
                photos.lastPathComponent,
            ])
        XCTAssertFalse(workspace.importingPhotos)
    }

    @MainActor
    func testFailedInitializationDoesNotImportOrSwitchProject() async throws {
        let cli = TestNewProjectCLIClient(failingCommand: "init")
        let workspace = workspace(cli: cli, defaults: try isolatedDefaults())
        let request = try NewProjectRequest(directories: [temporaryFolder()])
        try workspace.createProject(request, name: "Failed", at: temporaryFolder())
        await waitForCreation(workspace)
        XCTAssertTrue(workspace.root.isEmpty)
        XCTAssertNotNil(workspace.errorMessage)
        let commands = await cli.requests
        XCTAssertEqual(commands.count, 1)
    }

    @MainActor
    func testImportFailureKeepsCreatedProjectAvailable() async throws {
        let cli = TestNewProjectCLIClient(failingCommand: "import")
        let workspace = workspace(cli: cli, defaults: try isolatedDefaults())
        let request = try NewProjectRequest(directories: [temporaryFolder()])
        try workspace.createProject(request, name: "Retained", at: temporaryFolder())
        await waitForCreation(workspace)
        XCTAssertNotNil(workspace.errorMessage)
        XCTAssertNotNil(workspace.inspection)
        XCTAssertFalse(workspace.root.isEmpty)
        XCTAssertFalse(workspace.importingPhotos)
    }

    @MainActor
    func testExistingProjectDropOpensAndBusyWorkspaceRejectsDrops() async throws {
        let folder = try temporaryFolder()
        try Data().write(to: folder.appendingPathComponent("project.bin"))
        let workspace = workspace(cli: TestNewProjectCLIClient(), defaults: try isolatedDefaults())
        workspace.busy = true
        XCTAssertFalse(workspace.startProjectFromDrop([folder]))
        workspace.busy = false
        XCTAssertTrue(workspace.startProjectFromDrop([folder]))
        XCTAssertNil(workspace.newProjectRequest)
        XCTAssertEqual(workspace.root, folder.resolvingSymlinksInPath().path)
        for _ in 0..<100 where workspace.openingProject { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertNotNil(workspace.inspection)
    }

    @MainActor
    private func waitForCreation(_ workspace: WorkspaceViewModel) async {
        for _ in 0..<100 where workspace.busy { try? await Task.sleep(for: .milliseconds(10)) }
        await workspace.reload()
        XCTAssertFalse(workspace.busy)
    }

    private func temporaryFolder() throws -> URL {
        let folder = URL.temporaryDirectory.appendingPathComponent("echo-new-project-\(UUID())", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: folder) }
        return folder
    }

    private func isolatedDefaults() throws -> UserDefaults {
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        addTeardownBlock { defaults.removePersistentDomain(forName: suite) }
        return defaults
    }

    @MainActor
    private func workspace(cli: CLIClient, defaults: UserDefaults) -> WorkspaceViewModel {
        WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard(),
            fileDialogLocations: FileDialogLocations(defaults: defaults))
    }
}
