import AppKit
import EchoRendering
import SceneKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class TextureRestorationTests: XCTestCase {
    func testDefaultsPersistenceAndTextureInvalidation() throws {
        let old = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(old.textureCorrectLensFlare)
        XCTAssertNil(old.textureRestoration)
        var changed = old
        changed.textureCorrectLensFlare = true
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: old, to: changed), .texture)
        changed.textureRestoration = TextureRestorationPainting(alignmentArtifact: "alignment-a", strokes: [stroke()])
        let roundTrip = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertTrue(roundTrip.textureCorrectLensFlare)
        XCTAssertEqual(roundTrip.textureRestoration, changed.textureRestoration)
        changed.textureCorrectLensFlare = false
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: old, to: changed), .texture)
    }

    @MainActor
    func testReversibleStrokesAlignmentAndPhotoSelection() {
        let model = TextureRestorationEditorModel()
        model.load(nil, alignment: "alignment-a")
        model.sourceImageId = "photo-a"
        model.followRun(nil, alignment: "alignment-a")
        XCTAssertEqual(model.sourceImageId, "photo-a", "Opening the brush must retain the comparison photo")
        model.strength = 0.5
        model.append(TexturePriorityStroke(weight: 2, samples: stroke().samples))
        let draft = model.painting
        XCTAssertEqual(draft.strokes[0].sourceImageId, "photo-a")
        XCTAssertEqual(draft.strokes[0].strength, 0.5)
        model.undo()
        XCTAssertNil(model.savedValue)
        model.redo()
        XCTAssertEqual(model.painting, draft)
        model.followRun(nil, alignment: "alignment-b")
        XCTAssertTrue(model.incompatible)
        XCTAssertNil(model.brush)
        model.append(TexturePriorityStroke(weight: 4, samples: stroke().samples))
        XCTAssertEqual(model.painting, draft)
        model.clear()
        XCTAssertFalse(model.incompatible)
        XCTAssertNil(model.savedValue)
        model.undo()
        XCTAssertEqual(model.painting, draft)
        model.load(nil, alignment: "alignment-c")
        XCTAssertTrue(model.sourceImageId.isEmpty)
        XCTAssertTrue(model.undoHistory.isEmpty)
    }

    @MainActor
    func testRestorationEditorWithSavedTexturedMesh() async throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_RESTORATION_FIXTURE"] else {
            throw XCTSkip("Set ECHO_RESTORATION_FIXTURE to a restored GLB from the processing tests.")
        }
        let file = URL(fileURLWithPath: path)
        let asset = try GlbAssetReader().read(file)
        let photo = Photo(
            id: "clean", name: "Clean source photo", source: file.lastPathComponent + ".source.png",
            preview: file.lastPathComponent + ".source.png", width: 64, height: 64, capturedAt: nil,
            camera: "Fixture", focalPixels: 32, enabled: true, sets: [], gps: nil, attitude: nil, metadata: [:])
        let camera = CameraPose(
            imageId: "clean", centre: [0, 0, 0], rotation: [1, 0, 0, 0, 1, 0, 0, 0, 1], focalPixels: 32,
            source: "fixture")
        let data = CameraInspectionData(root: file.deletingLastPathComponent(), cameras: [camera], photos: [photo])
        let scene = NativeSceneFactory().make(
            reconstruction: nil, points: [], photos: [], root: file.deletingLastPathComponent(),
            surface: asset.surface, uvs: asset.uvs, texture: asset.image, meshMode: .textured)
        let domain = "echo-restoration-preview-\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        defer { defaults.removePersistentDomain(forName: domain) }
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: TestProjectManagementCLIClient()),
            project: file.deletingLastPathComponent().path,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
        let model = TextureRestorationEditorModel()
        model.load(nil, alignment: "alignment-a")
        model.strength = 0.5
        let controller = SceneViewportController()
        let host = NSHostingView(
            rootView: HStack {
                Artifact3DViewer(
                    presentation: ArtifactPresentation(
                        title: "Restored mesh", detail: "Saved photo restoration fixture", scene: scene,
                        cameraInspection: data),
                    openFeatures: { _ in }, controller: controller, showGround: .constant(false),
                    texturePainting: model.painting.overlay, textureBrush: model.brush, showTexturePriority: false,
                    restorationModel: model)
                Divider()
                TextureRestorationEditor(workspace: workspace, model: model, data: data).frame(width: 300)
            }.padding(12).background(Color(nsColor: .windowBackgroundColor)))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 1100, height: 800), styleMask: [.titled], backing: .buffered,
            defer: false)
        window.contentView = host
        window.orderFront(nil)
        defer { window.orderOut(nil) }
        host.layoutSubtreeIfNeeded()
        try await Task.sleep(for: .milliseconds(500))
        let view = try XCTUnwrap(controller.view)
        let location = view.projectPoint(SCNVector3(-0.3, -0.3, 4))
        view.updateRestorationCameras(at: NSPoint(x: location.x, y: location.y))
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertEqual(model.sourceImageId, "clean", "The saved surface selects its visible source automatically")
        XCTAssertNotNil(
            view.textureBrush.sample(at: NSPoint(x: location.x, y: location.y), in: view),
            "The restoration brush can pick the saved mesh")
        if let output = environment["ECHO_TEST_RESTORATION_RENDER"] {
            let bitmap = try XCTUnwrap(host.bitmapImageRepForCachingDisplay(in: host.bounds))
            host.cacheDisplay(in: host.bounds, to: bitmap)
            try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: URL(fileURLWithPath: output))
            let sceneBitmap = try XCTUnwrap(NSBitmapImageRep(data: XCTUnwrap(view.snapshot().tiffRepresentation)))
            try XCTUnwrap(sceneBitmap.representation(using: .png, properties: [:])).write(
                to: URL(fileURLWithPath: output + ".scene.png"))
        }
    }

    private func stroke() -> TextureRestorationStroke {
        TextureRestorationStroke(
            sourceImageId: "photo-a",
            samples: [TextureBrushSample(centre: [0, 0, 0], normal: [0, 0, 1], radius: 2, depth: 0.5)])
    }
}
