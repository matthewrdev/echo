import AppKit
import EchoRendering
import SwiftUI
import XCTest

@testable import EchoDesktop

final class TextureAtlasViewerTests: XCTestCase {
    func testRasterKeepsSubpixelTrianglesAndRevealsTheirEdgesOnZoom() throws {
        let path = CGMutablePath()
        for y in 0..<10 {
            for x in 0..<10 {
                path.move(to: CGPoint(x: x * 100, y: y * 100))
                path.addLine(to: CGPoint(x: x * 100 + 5, y: y * 100))
                path.addLine(to: CGPoint(x: x * 100, y: y * 100 + 5))
                path.closeSubpath()
            }
        }
        let overview = NSBitmapImageRep(
            cgImage: try XCTUnwrap(
                TextureAtlasWireframeRaster.render(
                    paths: [path], visible: CGRect(x: 0, y: 0, width: 1000, height: 1000), pixelsPerUnit: 0.01)))
        for y in 0..<10 {
            for x in 0..<10 {
                let color = try XCTUnwrap(overview.colorAt(x: x, y: y)).usingColorSpace(.deviceRGB)!
                XCTAssertEqual(color.greenComponent, 1, accuracy: 0.01, "No subpixel triangle is dropped")
                XCTAssertEqual(color.alphaComponent, 1, accuracy: 0.01)
            }
        }
        let detail = NSBitmapImageRep(
            cgImage: try XCTUnwrap(
                TextureAtlasWireframeRaster.render(
                    paths: [path], visible: CGRect(x: 400, y: 500, width: 10, height: 10), pixelsPerUnit: 10)))
        XCTAssertEqual(detail.pixelsWide, 100)
        XCTAssertEqual(try XCTUnwrap(detail.colorAt(x: 25, y: 0)).alphaComponent, 1, accuracy: 0.01)
        XCTAssertEqual(try XCTUnwrap(detail.colorAt(x: 25, y: 25)).alphaComponent, 1, accuracy: 0.01)
        XCTAssertEqual(try XCTUnwrap(detail.colorAt(x: 25, y: 40)).alphaComponent, 0, accuracy: 0.01)
    }

    func testRasterClipsLongEdgesToViewportAndBoundsBackingImage() throws {
        let path = CGMutablePath()
        path.move(to: CGPoint(x: -1_000_000, y: 5))
        path.addLine(to: CGPoint(x: 1_000_000, y: 5))
        let image = try XCTUnwrap(
            TextureAtlasWireframeRaster.render(
                paths: [path], visible: CGRect(x: 0, y: 0, width: 10, height: 10), pixelsPerUnit: 10))
        let bitmap = NSBitmapImageRep(cgImage: image)
        for x in 0..<100 {
            XCTAssertEqual(try XCTUnwrap(bitmap.colorAt(x: x, y: 50)).alphaComponent, 1, accuracy: 0.01)
        }
        let bounded = try XCTUnwrap(
            TextureAtlasWireframeRaster.render(
                paths: [], visible: CGRect(x: 0, y: 0, width: 10000, height: 1), pixelsPerUnit: 100))
        XCTAssertEqual(bounded.width, 4096)
        XCTAssertEqual(bounded.height, 1)
    }

    func testWireframeUsesSavedUvCornersWithTopLeftOrigin() throws {
        let surface = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 0], [1, 0, 0], [0, 1, 0]],
            faces: [[0, 1, 2], [3, 4, 5]], sourceImages: [])
        var artifact = TextureArtifact(
            uvs: [[0.1, 0.2], [0.4, 0.2], [0.1, 0.4], [0.6, 0.7], [0.9, 0.7], [0.6, 0.9]],
            size: 100, meshFile: nil, chartCount: 2, coverageFraction: nil)
        let paths = try TextureAtlasWireframe.paths(surface: surface, artifact: artifact)
        var corners: [CGPoint] = []
        var closures = 0
        for path in paths {
            path.applyWithBlock { element in
                if element.pointee.type == .closeSubpath {
                    closures += 1
                } else {
                    corners.append(element.pointee.points[0])
                }
            }
        }
        XCTAssertEqual(closures, 2)
        XCTAssertEqual(
            corners,
            [
                CGPoint(x: 10, y: 20), CGPoint(x: 40, y: 20), CGPoint(x: 10, y: 40),
                CGPoint(x: 60, y: 70), CGPoint(x: 90, y: 70), CGPoint(x: 60, y: 90),
            ])
        artifact.uvs[4][0] = .nan
        XCTAssertThrowsError(try TextureAtlasWireframe.paths(surface: surface, artifact: artifact))
    }

    @MainActor
    func testUvOverlayAlignsWithTextureAndModeChangesKeepViewport() async throws {
        let image = NSImage(size: NSSize(width: 100, height: 100))
        image.lockFocus()
        NSColor.white.setFill()
        NSRect(x: 0, y: 0, width: 100, height: 100).fill()
        image.unlockFocus()
        let surface = Surface(vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0]], faces: [[0, 1, 2]], sourceImages: [])
        let artifact = TextureArtifact(
            uvs: [[0.1, 0.2], [0.9, 0.2], [0.1, 0.4]], size: 100,
            meshFile: nil, chartCount: 1, coverageFraction: nil)
        let data = TextureAtlasPresentation(
            image: image,
            coverage: try TextureAtlasCoverageRaster.render(
                surface: surface, artifact: artifact, image: image, gutter: 2, metricScale: false),
            triangles: try TextureAtlasWireframe.paths(surface: surface, artifact: artifact))
        let view = InteractiveCanvasView(frame: NSRect(x: 0, y: 0, width: 500, height: 500))
        view.renderer = TextureAtlasCanvasRenderer(data: data, mode: .uvs)
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: bitmap)
        let edge = try XCTUnwrap(bitmap.colorAt(x: bitmap.pixelsWide / 2, y: bitmap.pixelsHigh * 212 / 1000))
            .usingColorSpace(.deviceRGB)!
        let mirrored = try XCTUnwrap(bitmap.colorAt(x: bitmap.pixelsWide / 2, y: bitmap.pixelsHigh * 788 / 1000))
            .usingColorSpace(.deviceRGB)!
        XCTAssertGreaterThan(edge.blueComponent - edge.redComponent, 0.25, "UV edge is cyan at the top of the image")
        XCTAssertGreaterThan(mirrored.redComponent, 0.95, "UVs must not be vertically mirrored")

        view.zoom(by: 3, at: CGPoint(x: 150, y: 180))
        let anchor = CGPoint(x: 200, y: 200)
        let before = try XCTUnwrap(view.imagePoint(at: anchor))
        for mode in TextureAtlasViewMode.allCases {
            view.renderer = TextureAtlasCanvasRenderer(data: data, mode: mode)
            XCTAssertEqual(view.imagePoint(at: anchor), before, "Mode changes preserve pan and zoom")
        }
        view.renderer = TextureAtlasCanvasRenderer(data: data, mode: .uvs)
        view.fit()
        view.zoom(by: 3, at: CGPoint(x: 250, y: 106))
        view.cacheDisplay(in: view.bounds, to: bitmap)
        let zoomedEdge = try XCTUnwrap(bitmap.colorAt(x: bitmap.pixelsWide / 2, y: bitmap.pixelsHigh * 212 / 1000))
            .usingColorSpace(.deviceRGB)!
        XCTAssertGreaterThan(
            zoomedEdge.blueComponent - zoomedEdge.redComponent, 0.25, "Zoom keeps the anchored UV edge aligned")
    }

    @MainActor
    func testSavedAtlasViewer() async throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let project = environment["ECHO_TEST_PROJECT"], let runID = environment["ECHO_TEST_RUN"] else {
            throw XCTSkip("Set ECHO_TEST_PROJECT and ECHO_TEST_RUN to inspect a saved texture atlas.")
        }
        let root = URL(fileURLWithPath: project)
        let run = try await SavedRunFixture.read(root, id: runID)
        let json = ArtifactJSONReader()
        let reader = SavedArtifactReader(
            scenes: NativeSceneFactory(), images: ArtifactImageRenderer(), glb: GlbAssetReader(),
            featureMatches: FeatureMatchIndexer(json: json),
            depths: SavedDepthArtifactReader(maps: DepthMapReader(), images: ArtifactImageRenderer(), json: json),
            fusion: SavedFusionArtifactReader(json: json, scenes: NativeSceneFactory()), json: json)
        let presentation = try await reader.load(
            root: root, run: run, stage: .texture, unit: nil, mode: "Atlas", slice: 0)
        let data = try XCTUnwrap(presentation.atlas)
        XCTAssertFalse(data.triangles.isEmpty)
        XCTAssertGreaterThan(data.coverage.statistics.coveredTexels, 0)
        let model = ArtifactViewModel(reader: reader)
        await model.configure(root: root.path, run: run, stage: .texture)
        XCTAssertTrue(model.modes.contains("Atlas"))
        XCTAssertFalse(model.modes.contains("Coverage"), "Atlas variants share one viewer")

        for mode in TextureAtlasViewMode.allCases {
            let view = NSHostingView(
                rootView: TextureAtlasViewport(data: data, mode: .constant(mode)).padding(16)
                    .background(Color.white).environment(\.colorScheme, .light))
            view.frame = NSRect(x: 0, y: 0, width: 1100, height: 850)
            let window = NSWindow(contentRect: view.frame, styleMask: [.borderless], backing: .buffered, defer: false)
            window.contentView = view
            defer { window.contentView = nil }
            view.layoutSubtreeIfNeeded()
            try await Task.sleep(for: .milliseconds(100))
            let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
            view.cacheDisplay(in: view.bounds, to: bitmap)
            if let output = environment["ECHO_TEST_RENDER_DIR"] {
                try FileManager.default.createDirectory(atPath: output, withIntermediateDirectories: true)
                try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(
                    to: URL(fileURLWithPath: output).appendingPathComponent("texture-\(mode.rawValue).png"))
            }
        }

        let zoomed = InteractiveCanvasView(frame: NSRect(x: 0, y: 0, width: 1100, height: 850))
        zoomed.renderer = TextureAtlasCanvasRenderer(data: data, mode: .uvs)
        zoomed.zoom(by: 10, at: CGPoint(x: 550, y: 425))
        let bitmap = try XCTUnwrap(zoomed.bitmapImageRepForCachingDisplay(in: zoomed.bounds))
        let started = Date()
        zoomed.cacheDisplay(in: zoomed.bounds, to: bitmap)
        let first = try XCTUnwrap(bitmap.representation(using: .png, properties: [:]))
        zoomed.cacheDisplay(in: zoomed.bounds, to: bitmap)
        XCTAssertEqual(
            first, bitmap.representation(using: .png, properties: [:]), "Cached redraw preserves every visible edge")
        print("Saved atlas zoom and cached redraw: \(Date().timeIntervalSince(started)) seconds")
        if let output = environment["ECHO_TEST_RENDER_DIR"] {
            try first.write(to: URL(fileURLWithPath: output).appendingPathComponent("texture-UVs-zoom.png"))
        }
    }
}
