import Foundation
import XCTest

@testable import EchoDesktop

final class ProjectCatalogTests: XCTestCase {
    func testLegacyClipsBecomeSharedFiltersWithoutClaimingNewPolygons() throws {
        let bytes = Data(
            #"{"id":"project","name":"Project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                .utf8)
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        project.catalog.geoPolygons = [ProjectGeoPolygon(id: "area", name: "Cliff")]
        project.settings.gpsPolygons = [GpsPolygon(id: "hole", mode: .exclude)]
        project.catalog = project.editableCatalog
        XCTAssertEqual(project.catalog.geoPolygons.map(\.id), ["area", "hole"])
        XCTAssertEqual(project.editableCatalog.artifacts[0].filters?.count, 2)
        project.catalog.geoPolygons.append(ProjectGeoPolygon(id: "other", name: "Other"))
        let selected = project.selectingArtifact("default")
        XCTAssertEqual(selected.settings.gpsPolygons.map(\.id), ["area", "hole"])
        XCTAssertEqual(selected.settings.gpsPolygons.map(\.mode), [.include, .exclude])
        project.catalog.artifacts[0].filters = []
        XCTAssertTrue(project.selectingArtifact("default").settings.gpsPolygons.isEmpty)
    }

    func testClipChangesOnlyInvalidateFusionWhenCameraSelectionIsUnchanged() throws {
        let bytes = Data(
            #"{"id":"project","name":"Project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                .utf8)
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        project.catalog = project.editableCatalog
        project.catalog.geoPolygons = [ProjectGeoPolygon(id: "area"), ProjectGeoPolygon(id: "target")]
        let camera = ProjectArtifactFilter(kind: "geographic", polygonIds: ["target"])
        var clip = ProjectArtifactFilter(kind: "clip", polygonIds: ["area"], polygonMode: "include")
        project.catalog.artifacts[0].filters = [camera]
        let before = project.selectingArtifact("default")
        XCTAssertTrue(before.settings.gpsPolygons.isEmpty)
        project.catalog.artifacts[0].filters = [camera, clip]
        let clipped = project.selectingArtifact("default")
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: before, to: clipped), .fusion)
        project.catalog.geoPolygons[0].vertices = [GpsPolygonVertex(latitude: -33, longitude: 150)]
        XCTAssertEqual(
            ProcessingImpact().firstChangedStage(from: clipped, to: project.selectingArtifact("default")), .fusion)
        clip.enabled = false
        project.catalog.artifacts[0].filters = [camera, clip]
        XCTAssertTrue(project.selectingArtifact("default").settings.gpsPolygons.isEmpty)
    }

    func testProjectRequiresCatalog() throws {
        let bytes = Data(#"{"id":"project","name":"Project","revision":1,"images":[],"settings":{},"hints":[]}"#.utf8)
        XCTAssertThrowsError(try JSONDecoder().decode(ProjectData.self, from: bytes))
    }

    func testSelectedArtefactUsesOwnSettingsAndAreaWithoutChangingProject() throws {
        let bytes = Data(
            #"{"id":"project","name":"Project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                .utf8)
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        var settings = project.settings
        settings.textureSize = 1024
        let polygon = ProjectGeoPolygon(
            id: "area", name: "Area",
            vertices: [
                GpsPolygonVertex(latitude: -33, longitude: 151),
                GpsPolygonVertex(latitude: -33, longitude: 151.001),
                GpsPolygonVertex(latitude: -33.001, longitude: 151),
            ])
        project.catalog = ProjectCatalog(
            artifacts: [
                ProjectArtifact(id: "default", name: "Default"),
                ProjectArtifact(id: "cliff", name: "Cliff", geoPolygonIds: ["area"], settings: settings),
            ], geoPolygons: [polygon])
        let selected = project.selectingArtifact("cliff")
        XCTAssertEqual(selected.settings.textureSize, 1024)
        XCTAssertEqual(selected.settings.gpsPolygons.first?.id, "area")
        XCTAssertEqual(selected.settings.gpsPolygons.first?.mode, .include)
        XCTAssertEqual(project.settings.textureSize, 4096)
        XCTAssertTrue(project.settings.gpsPolygons.isEmpty)
        XCTAssertEqual(project.selectingArtifact("default").settings.textureSize, 4096)
        let decoded = try JSONDecoder().decode(ProjectCatalog.self, from: JSONEncoder().encode(project.catalog))
        XCTAssertEqual(decoded.artifacts.count, 2)
    }

    func testInputSelectionsDefaultToAllAndMatchProcessingInputs() throws {
        let photos = ["a", "b", "disabled"].map { id -> [String: Any] in
            [
                "id": id, "name": id, "source": "photo.jpg", "preview": "", "width": 64, "height": 64,
                "camera": "Camera", "focalPixels": 64, "enabled": id != "disabled", "sets": [], "metadata": [:],
            ]
        }
        let bytes = try JSONSerialization.data(withJSONObject: [
            "id": "project", "name": "Project", "revision": 1, "images": photos, "settings": [:], "hints": [],
            "catalog": ProjectFixture.catalog,
        ])
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        let areas = ["first", "second"].map { ProjectGeoPolygon(id: $0, name: $0) }
        project.catalog = ProjectCatalog(geoPolygons: areas)
        let all = project.selectingArtifact("default")
        XCTAssertEqual(all.images.filter(\.enabled).map(\.id), ["a", "b"])
        XCTAssertEqual(all.settings.gpsPolygons.map(\.id), ["first", "second"])
        project.catalog.artifacts[0].imageIds = ["b", "disabled"]
        project.catalog.artifacts[0].geoPolygonIds = ["second"]
        let selected = project.selectingArtifact("default")
        XCTAssertEqual(selected.images.filter(\.enabled).map(\.id), ["b"])
        XCTAssertEqual(selected.settings.gpsPolygons.map(\.id), ["second"])
        XCTAssertEqual(project.images.filter(\.enabled).count, 2)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: all, to: selected), .features)
        let decoded = try JSONDecoder().decode(ProjectCatalog.self, from: JSONEncoder().encode(project.catalog))
        XCTAssertEqual(decoded.artifacts[0].imageIds, ["b", "disabled"])
        XCTAssertEqual(decoded.artifacts[0].geoPolygonIds, ["second"])
        project.catalog.artifacts[0].imageIds = []
        project.catalog.artifacts[0].geoPolygonIds = []
        let none = project.selectingArtifact("default")
        XCTAssertTrue(none.images.filter(\.enabled).isEmpty)
        XCTAssertTrue(none.settings.gpsPolygons.isEmpty)
    }

    func testClearedMapSelectionPreservesExclusionsWithoutActivatingCatalogueAreas() throws {
        let bytes = Data(
            #"{"id":"project","name":"Project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                .utf8)
        var project = try JSONDecoder().decode(ProjectData.self, from: bytes)
        project.catalog = ProjectCatalog(geoPolygons: [ProjectGeoPolygon(id: "saved-area", name: "Saved area")])
        project.catalog.artifacts[0].geoPolygonIds = []
        project.settings.gpsPolygons = [GpsPolygon(id: "cutout", mode: .exclude, vertices: [])]
        let excluded = project.selectingArtifact("default")
        XCTAssertEqual(excluded.settings.gpsPolygons.map(\.id), ["cutout"])
        XCTAssertEqual(excluded.settings.gpsPolygons.first?.mode, .exclude)
        project.settings.gpsPolygons = []
        XCTAssertTrue(project.selectingArtifact("default").settings.gpsPolygons.isEmpty)
        XCTAssertEqual(project.catalog.geoPolygons.map(\.id), ["saved-area"])
    }

    @MainActor
    func testNamedArtefactRunIncludesItsID() async throws {
        let cli = TestPipelineGroupCLIClient()
        let suite = "EchoTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "/tmp/echo-artifact-test.echo",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard(),
            processingQueue: TestWorkspaceQueue.make(cli: cli))
        await workspace.reload()
        var project = try XCTUnwrap(workspace.inspection?.project)
        var settings = project.settings
        settings.textureSize = 1024
        settings.colourGrade = ColourGrade(exposure: 1)
        settings.texturePriority = TexturePriorityPainting(alignmentArtifact: "cliff-alignment")
        settings.textureRestoration = TextureRestorationPainting(alignmentArtifact: "cliff-alignment")
        project.catalog = ProjectCatalog(artifacts: [
            ProjectArtifact(id: "default", name: "Default"),
            ProjectArtifact(id: "cliff", name: "Cliff", settings: settings),
        ])
        workspace.inspection = Inspection(
            projectRoot: workspace.root, project: project, run: nil, reconstruction: nil, cloud: nil)
        workspace.selectedArtifactID = "cliff"
        XCTAssertEqual(workspace.processingSettings?.textureSize, 1024)
        XCTAssertEqual(workspace.colourGrading.grade.exposure, 1)
        XCTAssertEqual(workspace.texturePriorityEditor.painting.alignmentArtifact, "cliff-alignment")
        XCTAssertEqual(workspace.textureRestorationEditor.painting.alignmentArtifact, "cliff-alignment")
        workspace.start(through: .mesh)
        for _ in 0..<200 where workspace.busy {
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTAssertNil(workspace.errorMessage)
        let arguments = try XCTUnwrap(cli.starts.last)
        let option = try XCTUnwrap(arguments.firstIndex(of: "--artifact"))
        XCTAssertEqual(arguments[option + 1], "cliff")
    }
}
