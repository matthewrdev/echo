import AppKit
import EchoAtlas
import XCTest

@testable import EchoMobile

final class MobileAtlasTests: XCTestCase {
    func testCoverageCountsSharedTrianglesOnceAndSeparatesPadding() throws {
        let mesh = fixture()
        let surface = MobileAtlasGeometry(mesh: mesh)
        let artifact = try MobileAtlasArtifact.read(mesh: mesh, metadata: nil, width: 8)
        let context = try XCTUnwrap(
            CGContext(
                data: nil, width: 8, height: 8, bitsPerComponent: 8, bytesPerRow: 32,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
        let result = try TextureAtlasCoverageRaster.render(
            surface: surface, artifact: artifact, image: XCTUnwrap(context.makeImage()),
            width: 8, height: 8, gutter: 1, metricScale: false)
        XCTAssertEqual(result.statistics.coveredTexels, 10)
        XCTAssertGreaterThan(result.statistics.paddingTexels, 0)
        XCTAssertEqual(result.statistics.coverage + result.statistics.padding + result.statistics.empty, 1)
        let bitmap = NSBitmapImageRep(cgImage: result.image)
        let mapped = try XCTUnwrap(bitmap.colorAt(x: 1, y: 1)).usingColorSpace(.deviceRGB)!
        let gap = try XCTUnwrap(bitmap.colorAt(x: 1, y: 6)).usingColorSpace(.deviceRGB)!
        XCTAssertEqual(mapped.redComponent, 1, accuracy: 0.01)
        XCTAssertGreaterThan(gap.blueComponent, gap.greenComponent, "UVs must keep their top-left origin")
    }

    func testOldModelsHaveUnknownPackingMetadataAndInvalidUvsAreRejected() throws {
        let mesh = fixture()
        var artifact = try MobileAtlasArtifact.read(mesh: mesh, metadata: nil, width: 8)
        XCTAssertNil(artifact.chartCount)
        XCTAssertNil(artifact.gutterPixels)
        XCTAssertNil(artifact.texelsPerWorldUnit)
        XCTAssertEqual(artifact.uvs[0], [0, 0])
        artifact.uvs[0][0] = .nan
        XCTAssertThrowsError(
            try TextureAtlasWireframe.paths(surface: MobileAtlasGeometry(mesh: mesh), artifact: artifact))
    }

    func testPackingMetadataDecodesEngineContract() throws {
        let artifact = try JSONDecoder().decode(
            MobileAtlasArtifact.self,
            from: Data(
                """
                {"size":2048,"gutterPixels":4,"chartCount":25,"texelsPerWorldUnit":12.5,
                "reusedIslandCount":3,"sharedSwatchCount":2,"layout":"Packed charts",
                "coverageFraction":0.8,"meanSeamDifferenceAfter":1.2}
                """.utf8))
        XCTAssertEqual(artifact.chartCount, 25)
        XCTAssertEqual(artifact.gutterPixels, 4)
        XCTAssertEqual(artifact.reusedIslandCount, 3)
        XCTAssertEqual(artifact.sharedSwatchCount, 2)
        XCTAssertEqual(artifact.meanSeamDifferenceAfter, 1.2)
    }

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

    private func fixture() -> MobileMesh {
        let coordinates: [Float] = [0, 0, 0.5, 0, 0, 0.5]
        let indices: [UInt32] = [0, 1, 2, 0, 1, 2]
        return MobileMesh(
            positions: Data(count: 36), textureCoordinates: coordinates.withUnsafeBytes { Data($0) },
            indices: indices.withUnsafeBytes { Data($0) }, texture: Data(), vertexCount: 3, triangleCount: 2)
    }
}
