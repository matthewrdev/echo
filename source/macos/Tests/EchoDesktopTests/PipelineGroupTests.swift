import AppKit
import EchoMaps
import SwiftUI
import XCTest

@testable import EchoDesktop

final class PipelineGroupTests: XCTestCase {
    func testGroupsCoverPipelineOnceInDependencyOrderAndExportIsSeparate() {
        XCTAssertEqual(PipelineGroup.allCases.flatMap(\.stages), PipelineStage.allCases)
        XCTAssertEqual(PipelineGroup.images.target, .alignment)
        XCTAssertEqual(PipelineGroup.pointCloud.target, .cloud)
        XCTAssertEqual(PipelineGroup.meshing.target, .mesh)
        XCTAssertEqual(PipelineGroup.texturing.stages, [.texture])
        XCTAssertEqual(PipelineGroup.export.stages, [.export])
        XCTAssertFalse(PipelineGroup.texturing.isExpandable)
        XCTAssertFalse(PipelineGroup.export.isExpandable)
        XCTAssertTrue(PipelineGroup.images.contains(.images))
        XCTAssertFalse(PipelineGroup.export.contains(.artifact(.texture)))
    }

    @MainActor
    func testGroupRunsIssueOneCommandThroughTheTargetAndPreventOverlappingRuns() async throws {
        let cli = TestPipelineGroupCLIClient()
        let workspace = try workspace(cli: cli)
        await workspace.reload()
        for group in PipelineGroup.allCases {
            let previousCount = cli.starts.count
            workspace.selectedRun = "historical-run"
            workspace.start(group: group)
            XCTAssertEqual(workspace.selectedRun, "latest")
            XCTAssertFalse(workspace.canRunGroups)
            workspace.start(group: .export)
            for _ in 0..<200 where workspace.busy {
                try await Task.sleep(for: .milliseconds(10))
            }
            XCTAssertFalse(workspace.busy)
            XCTAssertNil(workspace.errorMessage)
            XCTAssertEqual(cli.starts.count, previousCount + 1)
            XCTAssertEqual(cli.starts.last, ["--target", group.target.rawValue, "--events", "ndjson"])
        }
        workspace.runs = [RunSummary(id: "active", status: "running", target: "export", created: "")]
        XCTAssertFalse(workspace.canRunGroups)
        workspace.start(group: .export)
        XCTAssertEqual(cli.starts.count, PipelineGroup.allCases.count)
    }

    @MainActor
    func testGroupRunsRequireTwoEnabledPhotographs() async throws {
        let cli = TestPipelineGroupCLIClient()
        let workspace = try workspace(cli: cli)
        XCTAssertFalse(workspace.canRunGroups)
        cli.enabledImages = 1
        await workspace.reload()
        XCTAssertFalse(workspace.canRunGroups)
        workspace.start(group: .images)
        XCTAssertTrue(cli.starts.isEmpty)
        cli.enabledImages = 2
        await workspace.reload()
        XCTAssertTrue(workspace.canRunGroups)
    }

    @MainActor
    func testRenderSavedRegion() async throws {
        try WindowedTests.requireOptIn()
        let env = ProcessInfo.processInfo.environment
        guard let path = env["ECHO_REGION_RENDER"], let root = env["ECHO_REGION_ROOT"],
            let cli = env["ECHO_REGION_CLI"], let artifact = env["ECHO_REGION_ID"]
        else { throw XCTSkip("Provide a saved region and CLI to inspect the native browser") }
        let workspace = try workspace(cli: ProcessCLIClient(executable: URL(fileURLWithPath: cli)), project: root)
        await workspace.reload()
        workspace.selectedArtifactID = artifact
        XCTAssertEqual(workspace.selectedProjectArtifact.id, artifact)
        let project = try XCTUnwrap(workspace.inspection?.project, workspace.errorMessage ?? "No project")
        try await workspace.loadRegionPreview()
        let preview = try XCTUnwrap(workspace.regionPreview)
        XCTAssertEqual(preview.revision, project.revision)
        let layers = RegionLayers(project: project, artifact: workspace.selectedProjectArtifact)
        XCTAssertFalse(layers.focus.isEmpty)
        if let source = env["ECHO_REGION_DEM"] {
            workspace.regionDEM = source
            let terrain = try await workspace.regionTerrain(source: source)
            let relief = try RegionRelief(grid: terrain)
            XCTAssertEqual(relief.image.corners.count, 4)
            XCTAssertTrue(relief.image.dataURL.hasPrefix("data:image/png;base64,"))
        }
        let settings = MapboxSettings(defaults: .standard, environment: env)
        for destination in [WorkspaceDestination.overview, .regionImages] {
            workspace.destination = destination
            try await capture(
                RegionView(workspace: workspace).environmentObject(settings), width: 940, height: 640,
                path: path + destination.title + ".png", delay: 1500)
        }
    }

    @MainActor
    func testRenderGroupedSidebar() async throws {
        try WindowedTests.requireOptIn()

        guard let path = ProcessInfo.processInfo.environment["ECHO_TEST_GROUP_RENDER"] else {
            throw XCTSkip("Set ECHO_TEST_GROUP_RENDER to capture the grouped sidebar")
        }
        let workspace = try workspace(cli: TestPipelineGroupCLIClient())
        await workspace.reload()
        workspace.destination = .artifact(.mesh)
        var project = try XCTUnwrap(workspace.inspection?.project)
        project.catalog = ProjectCatalog(
            artifacts: [ProjectArtifact(id: "default", name: "Default"), ProjectArtifact(id: "cliff", name: "Cliff")],
            geoPolygons: [
                ProjectGeoPolygon(id: "north", name: "North face"), ProjectGeoPolygon(id: "south", name: "South face"),
            ])
        workspace.inspection = Inspection(
            projectRoot: workspace.root, project: project, run: nil, reconstruction: nil, cloud: nil)
        project.catalog.terrainLayers = [ProjectTerrainLayer(name: "Regional terrain", elevationSource: "terrain.tif")]
        project.catalog.demSources = [
            ProjectDemSource(id: "survey", name: "Survey DEM", source: "dem.tif", verticalDatum: "AHD")
        ]
        project.catalog.artifacts[0].filters = [
            ProjectArtifactFilter(kind: "geographic", polygonIds: ["north"]),
            ProjectArtifactFilter(kind: "dem", polygonIds: ["north"], demSourceId: "survey"),
            ProjectArtifactFilter(kind: "imageSet", imageSets: ["Flight 1"]),
            ProjectArtifactFilter(kind: "clip", polygonIds: ["north"], polygonMode: "include"),
        ]
        workspace.inspection = Inspection(
            projectRoot: workspace.root, project: project, run: nil, reconstruction: nil, cloud: nil)
        try await capture(ProjectSidebar(workspace: workspace), width: 340, height: 1100, path: path)
        try await capture(
            ProjectDemSourceEditor(workspace: workspace, source: ProjectDemSource(providerId: "elvis")),
            width: 680, height: 500, path: path + "-dem.png")
        try await capture(
            ArtifactFilterEditor(
                workspace: workspace, artifactID: "default", filter: project.catalog.artifacts[0].filters![1]),
            width: 560, height: 620, path: path + "-filter.png")
        try await capture(
            ArtifactFilterEditor(
                workspace: workspace, artifactID: "default", filter: project.catalog.artifacts[0].filters![3]),
            width: 560, height: 620, path: path + "-clip.png")
        try await capture(
            ProjectArtifactEditor(
                workspace: workspace,
                artifact: ProjectArtifact(name: "New artefact", imageIds: ["photo-0"], usesClipFilters: true)),
            width: 580, height: 640, path: path + "-editor.png")
    }

    @MainActor
    private func capture<Content: View>(
        _ content: Content, width: Double, height: Double, path: String, delay: Int = 250
    ) async throws {
        let view = NSHostingView(rootView: content.environment(\.colorScheme, .light).background(Color.white))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: width, height: height), styleMask: [.borderless],
            backing: .buffered, defer: false)
        window.contentView = view
        window.orderFront(nil)
        defer { window.orderOut(nil) }
        try await Task.sleep(for: .milliseconds(delay))
        view.layoutSubtreeIfNeeded()
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: bitmap)
        try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: URL(fileURLWithPath: path))
    }

    @MainActor
    private func workspace(cli: CLIClient, project: String = "/tmp/echo-pipeline-group-test.echo") throws
        -> WorkspaceViewModel
    {
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        addTeardownBlock { defaults.removePersistentDomain(forName: suite) }
        return WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: project,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults),
            clipboard: SystemTextClipboard(), processingQueue: TestWorkspaceQueue.make(cli: cli))
    }
}
