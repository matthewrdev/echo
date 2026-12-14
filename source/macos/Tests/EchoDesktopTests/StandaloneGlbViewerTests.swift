import AppKit
import EchoRendering
import SwiftUI
import XCTest

@testable import EchoDesktop

final class StandaloneGlbViewerTests: XCTestCase {
    @MainActor
    func testSavedGLBInformationAndTextureViews() async throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_TEST_COMPLETED_GLB"], let output = environment["ECHO_TEST_RENDER_DIR"] else {
            throw XCTSkip("Set ECHO_TEST_COMPLETED_GLB and ECHO_TEST_RENDER_DIR to inspect a saved GLB.")
        }
        let file = URL(fileURLWithPath: path)
        let reader = StandaloneModelReader(glb: GlbAssetReader(), scenes: NativeSceneFactory())
        let document = try await reader.open(file)
        let asset = try XCTUnwrap(document.asset)
        let atlas = try await StandaloneModelPreview.atlas(asset)
        XCTAssertGreaterThan(atlas.coverage.statistics.coveredTexels, 0)
        XCTAssertLessThanOrEqual(atlas.coverage.statistics.coverage, 1)
        let directory = URL(fileURLWithPath: output)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try await capture(
            GlbInformationView(information: document.information), to: directory.appendingPathComponent("glb-info.png"))
        for mode in TextureAtlasViewMode.available(semanticsAvailable: false) {
            try await capture(
                TextureAtlasViewport(data: atlas, mode: .constant(mode)).padding(12),
                to: directory.appendingPathComponent("glb-atlas-\(mode.rawValue).png"))
        }
        try await capture(
            StandaloneModelView(url: file, reader: reader), to: directory.appendingPathComponent("glb-window.png"))
    }

    @MainActor
    private func capture<Content: View>(_ content: Content, to url: URL) async throws {
        let view = NSHostingView(rootView: content.background(Color.white).environment(\.colorScheme, .light))
        view.frame = NSRect(x: 0, y: 0, width: 1200, height: 800)
        let window = NSWindow(contentRect: view.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = view
        defer { window.contentView = nil }
        view.layoutSubtreeIfNeeded()
        try await Task.sleep(for: .seconds(2))
        view.layoutSubtreeIfNeeded()
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: bitmap)
        try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: url)
    }
}
