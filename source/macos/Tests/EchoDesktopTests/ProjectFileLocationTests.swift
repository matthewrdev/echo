import Foundation
import XCTest

@testable import EchoDesktop

final class ProjectFileLocationTests: XCTestCase {
    func testFileAndFolderResolveToTheSameProject() throws {
        let root = try temporaryFolder()
        let file = root.appendingPathComponent("North face.echo")
        try Data([1]).write(to: file)
        XCTAssertEqual(ProjectFileLocation.root(file), root)
        XCTAssertEqual(
            ProjectFileLocation.manifest(in: root)?.resolvingSymlinksInPath(), file.resolvingSymlinksInPath())
        XCTAssertEqual(ProjectFileLocation.canonical(root.path), file.resolvingSymlinksInPath().path)
        XCTAssertNotNil(WorkspacePollFiles.read(root: root.path, selectedRun: nil, activeRun: nil))
        try Data([2]).write(to: root.appendingPathComponent("Other.echo"))
        XCTAssertNil(ProjectFileLocation.manifest(in: root))
    }

    func testRecentHistoryMigratesAndDeduplicatesWithoutChangingDates() throws {
        let parent = try temporaryFolder()
        let root = parent.appendingPathComponent("Cliff", isDirectory: true)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        let file = root.appendingPathComponent("Cliff.echo")
        try Data([1]).write(to: file)
        let legacy = parent.appendingPathComponent("Cliff.echo")
        let date = Date(timeIntervalSince1970: 1_000)
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let entries = [
            RecentProject(path: legacy.path, name: "Cliff", lastOpened: date),
            RecentProject(path: root.path, name: "Older", lastOpened: date.addingTimeInterval(-10)),
            RecentProject(
                path: parent.appendingPathComponent("Unavailable.echo").path, name: "Unavailable", lastOpened: date),
        ]
        defaults.set(try JSONEncoder().encode(entries), forKey: "recentProjectsV1")
        let store = UserDefaultsRecentProjectStore(defaults: defaults)
        let migrated = store.load()
        XCTAssertEqual(migrated.count, 2)
        let project = try XCTUnwrap(migrated.first { $0.name == "Cliff" })
        XCTAssertEqual(project.path, file.resolvingSymlinksInPath().path)
        XCTAssertEqual(project.lastOpened, date)
        XCTAssertEqual(ProjectFileLocation.root(legacy), root)
        let saved = try JSONDecoder().decode(
            [RecentProject].self, from: XCTUnwrap(defaults.data(forKey: "recentProjectsV1")))
        XCTAssertEqual(saved.map(\.path), migrated.map(\.path))
        XCTAssertEqual(store.remove(path: root.path).count, 1)
    }

    @MainActor
    func testOpeningAProjectFileUsesItsParentForArtifacts() async throws {
        let root = try temporaryFolder()
        let file = root.appendingPathComponent("Cliff.echo")
        try Data([1]).write(to: file)
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: TestNewProjectCLIClient()), project: "",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
        workspace.openProject(at: file)
        for _ in 0..<100 where workspace.openingProject { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(workspace.root, root.path)
        XCTAssertNotNil(workspace.inspection)
        XCTAssertEqual(workspace.recentProjects.first?.path, file.resolvingSymlinksInPath().path)
    }

    private func temporaryFolder() throws -> URL {
        let folder = URL.temporaryDirectory.appendingPathComponent("echo-file-location-\(UUID())", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        let canonical = folder.resolvingSymlinksInPath()
        addTeardownBlock { try? FileManager.default.removeItem(at: canonical) }
        return canonical
    }
}
