import AppKit
import XCTest

@testable import EchoDesktop
@testable import EchoRendering

final class GlbAtlasTests: XCTestCase {
    func testRectangularCoverageCountsOverlappingTrianglesOnceAndClipsTile() throws {
        let surface = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0]], faces: [[0, 1, 2], [0, 1, 2]], sourceImages: [])
        let uvs = [[0.0, 0.0], [1, 0], [0, 1]]
        let image = try image(width: 8, height: 4)
        let artifact = TextureArtifact(uvs: uvs, size: 8, meshFile: nil, chartCount: nil, coverageFraction: nil)
        let coverage = try TextureAtlasCoverageRaster.render(
            surface: surface, artifact: artifact, image: image, width: 8, height: 4, gutter: nil, metricScale: false)
        XCTAssertEqual(coverage.statistics.totalTexels, 32)
        XCTAssertEqual(coverage.statistics.coveredTexels, 16)
        XCTAssertEqual(coverage.statistics.coverage, 0.5)
        XCTAssertEqual(coverage.statistics.emptyTexels, 16)
        XCTAssertEqual(coverage.image.size, NSSize(width: 8, height: 4))
        let paths = try TextureAtlasWireframe.paths(surface: surface, uvs: uvs, width: 8, height: 4)
        XCTAssertEqual(paths.first?.boundingBoxOfPath, CGRect(x: 0, y: 0, width: 8, height: 4))
        let outside = TextureArtifact(
            uvs: [[-2, -2], [-1, -2], [-2, -1]], size: 8, meshFile: nil, chartCount: nil, coverageFraction: nil)
        let clipped = try TextureAtlasCoverageRaster.render(
            surface: surface, artifact: outside, image: image, width: 8, height: 4, gutter: nil, metricScale: false)
        XCTAssertEqual(clipped.statistics.coveredTexels, 0)
    }

    func testLargeTextureAnalysisIsBoundedWithoutResizingSourceImage() async throws {
        let image = try image(width: 4096, height: 1024)
        let asset = GlbAsset(
            surface: Surface(vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0]], faces: [[0, 1, 2]], sourceImages: []),
            uvs: [[0, 0], [1, 0], [0, 1]], image: image)
        let atlas = try await StandaloneModelPreview.atlas(asset)
        XCTAssertTrue(atlas.image === image)
        XCTAssertEqual(atlas.coverage.statistics.width, 2048)
        XCTAssertEqual(atlas.coverage.statistics.height, 512)
        XCTAssertEqual(atlas.coverage.statistics.coverage, 0.5, accuracy: 0.001)
    }

    private func image(width: Int, height: Int) throws -> NSImage {
        let bitmap = try XCTUnwrap(
            NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8,
                samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                bytesPerRow: width * 4, bitsPerPixel: 32))
        let image = NSImage(size: NSSize(width: width, height: height))
        image.addRepresentation(bitmap)
        return image
    }
}
