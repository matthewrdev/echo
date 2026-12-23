import AppKit
import XCTest

@testable import EchoDesktop

final class ProjectManagementTests: XCTestCase {
    @MainActor
    func testStageOptionsTargetClickedStageAndProjectSettingsOpenQuality() throws {
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let model = workspace(
            cli: TestProjectManagementCLIClient(), store: UserDefaultsRecentProjectStore(defaults: defaults),
            project: "")
        model.selectedStage = .texture

        model.showProcessingSettings(for: .depth)
        XCTAssertEqual(model.settingsSection, .stage(.depth))
        XCTAssertEqual(model.sheet, .settings)
        XCTAssertEqual(model.selectedStage, .texture)

        model.showImageSettings()
        XCTAssertEqual(model.settingsSection, .images)
        XCTAssertEqual(model.sheet, .settings)
        XCTAssertEqual(model.selectedStage, .texture)

        model.showProcessingSettings()
        XCTAssertEqual(model.settingsSection, .quality)
    }

    @MainActor
    func testCloneAddsNewRecentProjectAndPassesSelectedArtifacts() async throws {
        let cli = TestProjectManagementCLIClient()
        cli.renameDestination = "/tmp/Copy.echo"
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let original = try XCTUnwrap(store.record(path: "/tmp/original.echo", name: "Original").first)
        let model = workspace(cli: cli, store: store, project: "")

        try await model.cloneRecent(original, name: "Copy", artifacts: ["artifacts/mesh/saved"])

        XCTAssertEqual(Set(model.recentProjects.map(\.path)), [original.path, "/tmp/Copy.echo"])
        XCTAssertEqual(model.recentProjects.first?.name, "Copy")
        XCTAssertEqual(
            cli.requests,
            [
                [
                    "--project", original.path, "project", "clone", "--name", "Copy", "--artifacts",
                    "artifacts/mesh/saved",
                ]
            ])
        XCTAssertTrue(model.root.isEmpty)
        XCTAssertFalse(model.busy)
    }

    @MainActor
    func testFailedCloneLeavesRecentProjectsUnchanged() async throws {
        let cli = TestProjectManagementCLIClient()
        cli.renameFailure = "Destination already exists"
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let original = try XCTUnwrap(store.record(path: "/tmp/original.echo", name: "Original").first)
        let model = workspace(cli: cli, store: store, project: "")

        do {
            try await model.cloneRecent(original, name: "Occupied", artifacts: [])
            XCTFail("Clone should fail")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("already exists"))
        }

        XCTAssertEqual(model.recentProjects.map(\.path), [original.path])
        XCTAssertFalse(model.busy)
    }

    @MainActor
    func testRenamingOpenProjectUpdatesTitleAndRecentPathWithoutChangingSelectedRun() async throws {
        for renameFolder in [false, true] {
            let cli = TestProjectManagementCLIClient()
            let suite = "EchoTests.\(UUID().uuidString)"
            let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
            defer { defaults.removePersistentDomain(forName: suite) }
            let store = UserDefaultsRecentProjectStore(defaults: defaults)
            let recent = try XCTUnwrap(store.record(path: "/tmp/old.echo", name: "Old").first)
            let model = workspace(cli: cli, store: store, project: recent.path)
            let data = try JSONDecoder().decode(ProjectData.self, from: cli.response)
            model.inspection = Inspection(projectRoot: recent.path, project: data, reconstruction: nil, cloud: nil)
            model.selectedRun = "retained-run"
            model.selectedStage = .mesh
            let destination = renameFolder ? "/tmp/New.echo" : recent.path
            cli.renameDestination = destination

            try await model.renameRecent(recent, name: "New", renameFolder: renameFolder)

            XCTAssertEqual(model.root, destination)
            XCTAssertEqual(model.inspection?.projectRoot, destination)
            XCTAssertEqual(model.inspection?.project.name, "New")
            XCTAssertEqual(model.selectedRun, "retained-run")
            XCTAssertEqual(model.selectedStage, .mesh)
            XCTAssertEqual(store.load().map(\.path), [destination])
            XCTAssertEqual(store.load().first?.name, "New")
            XCTAssertEqual(cli.requests.first?.contains("--rename-folder"), renameFolder)
            XCTAssertFalse(model.busy)
            XCTAssertFalse(model.renamingProject)
        }
    }

    @MainActor
    func testFailedRenamePreservesOpenPathAndRecentEntry() async throws {
        let cli = TestProjectManagementCLIClient()
        cli.renameFailure = "Destination already exists"
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let recent = try XCTUnwrap(store.record(path: "/tmp/original.echo", name: "Original").first)
        let model = workspace(cli: cli, store: store, project: recent.path)
        do {
            try await model.renameRecent(recent, name: "Occupied", renameFolder: true)
            XCTFail("Rename should fail")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("already exists"))
        }
        XCTAssertEqual(model.root, recent.path)
        XCTAssertEqual(store.load().first?.name, "Original")
        XCTAssertEqual(store.load().first?.path, recent.path)
        XCTAssertFalse(model.busy)
        XCTAssertFalse(model.renamingProject)
    }

    @MainActor
    func testFinalConfirmationRequiresAnExactNameAndExplicitClick() {
        let confirmation = ProjectDeletionConfirmation(folder: FileManager.default.temporaryDirectory)
        for name in ["", "Previous name", "saved project", "Saved project"] {
            let confirmed = confirmation.confirm(name: "Saved project") { alert in
                XCTAssertEqual(alert.buttons.map(\.title), ["Cancel", "Delete Permanently"])
                XCTAssertEqual(alert.buttons.map(\.keyEquivalent), ["\u{1b}", ""])
                XCTAssertEqual(alert.buttons.last?.hasDestructiveAction, true)
                XCTAssertEqual(alert.buttons.last?.isEnabled, false)
                guard let field = alert.accessoryView as? NSTextField else {
                    XCTFail("Final confirmation must require the project name")
                    return .alertFirstButtonReturn
                }
                XCTAssertTrue(field.stringValue.isEmpty)
                field.stringValue = name
                NotificationCenter.default.post(name: NSControl.textDidChangeNotification, object: field)
                XCTAssertEqual(alert.buttons.last?.isEnabled, name == "Saved project")
                // Even a forced affirmative response must fail with the wrong name.
                return name == "Saved project" ? .alertFirstButtonReturn : .alertSecondButtonReturn
            }
            XCTAssertFalse(confirmed)
        }
    }

    @MainActor
    func testDeletionRequiresBothConfirmationsAndTheNameOnDisk() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".echo")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let cli = TestProjectManagementCLIClient()
        let manifest = folder.appendingPathComponent("project.echo")
        try cli.response.write(to: manifest)
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let recent = try XCTUnwrap(store.record(path: folder.path, name: "Previous name").first)
        let workspace = workspace(cli: cli, store: store, project: "")
        let info = ["--project", recent.path, "project", "info"]
        let folderPath = folder.resolvingSymlinksInPath().path

        await workspace.deleteRecent(recent) { alert in
            XCTAssertTrue(alert.messageText.contains(recent.name))
            XCTAssertTrue(alert.informativeText.contains(folderPath))
            XCTAssertEqual(alert.buttons.map(\.title), ["Cancel", "Continue…"])
            XCTAssertEqual(alert.buttons.map(\.keyEquivalent), ["\u{1b}", ""])
            return .alertFirstButtonReturn
        }
        XCTAssertTrue(cli.requests.isEmpty)
        XCTAssertEqual(store.load().map(\.path), [recent.path])

        var prompts = 0
        await workspace.deleteRecent(recent) { alert in
            prompts += 1
            if prompts == 1 { return .alertSecondButtonReturn }
            XCTAssertTrue(alert.messageText.contains("Saved project"))
            XCTAssertTrue(alert.informativeText.contains(folderPath))
            return .alertFirstButtonReturn
        }
        XCTAssertEqual(prompts, 2)
        XCTAssertEqual(cli.requests, [info])
        XCTAssertEqual(workspace.recentProjects.map(\.path), [recent.path])
        XCTAssertEqual(store.load().map(\.path), [recent.path])
        XCTAssertEqual(try Data(contentsOf: manifest), cli.response)
        XCTAssertFalse(workspace.busy)

        await workspace.deleteRecent(recent) { alert in
            if let field = alert.accessoryView as? NSTextField {
                field.stringValue = "Saved project"
                NotificationCenter.default.post(name: NSControl.textDidChangeNotification, object: field)
            }
            return .alertSecondButtonReturn
        }
        XCTAssertEqual(
            cli.requests, [info, info, ["--project", recent.path, "project", "delete", "--confirm", "saved-project"]])
        XCTAssertTrue(workspace.recentProjects.isEmpty)
        XCTAssertTrue(store.load().isEmpty)
        XCTAssertFalse(workspace.busy)
    }

    @MainActor
    func testDeletingAnAlreadyMissingFolderRemovesTheStaleEntryAndFailedOpenState() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".echo")
        let cli = TestProjectManagementCLIClient()
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let recent = try XCTUnwrap(store.record(path: folder.path, name: "Missing project").first)
        let workspace = workspace(cli: cli, store: store, project: recent.path)
        workspace.openingError = "Not an Echo project"
        await workspace.deleteRecent(recent) { alert in
            XCTAssertEqual(alert.buttons.map(\.title), ["Cancel", "Remove from Recents"])
            return .alertFirstButtonReturn
        }
        XCTAssertEqual(store.load().map(\.path), [recent.path])
        XCTAssertEqual(workspace.root, recent.path)
        XCTAssertEqual(workspace.openingError, "Not an Echo project")

        await workspace.deleteRecent(recent) { _ in .alertSecondButtonReturn }
        XCTAssertTrue(workspace.recentProjects.isEmpty)
        XCTAssertTrue(store.load().isEmpty)
        XCTAssertTrue(workspace.root.isEmpty)
        XCTAssertNil(workspace.openingError)
        XCTAssertTrue(cli.requests.isEmpty)
        XCTAssertFalse(FileManager.default.fileExists(atPath: folder.path))
    }

    @MainActor
    func testFolderWithoutManifestIsPreservedWithRecoveryInstructions() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".echo")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let retained = folder.appendingPathComponent("keep.txt")
        try Data("saved files".utf8).write(to: retained)
        let cli = TestProjectManagementCLIClient()
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let recent = try XCTUnwrap(store.record(path: folder.path, name: "Old folder").first)
        let workspace = workspace(cli: cli, store: store, project: "")

        await workspace.deleteRecent(recent) { alert in
            XCTAssertEqual(alert.buttons.last?.title, "Continue…")
            return .alertSecondButtonReturn
        }

        XCTAssertTrue(try XCTUnwrap(workspace.openingError).contains("Finder"))
        XCTAssertEqual(try Data(contentsOf: retained), Data("saved files".utf8))
        XCTAssertEqual(workspace.recentProjects.count, 1)
        XCTAssertTrue(cli.requests.isEmpty)
    }

    @MainActor
    private func workspace(cli: CLIClient, store: RecentProjectStore, project: String) -> WorkspaceViewModel {
        WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: project,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: store, clipboard: SystemTextClipboard())
    }
}
