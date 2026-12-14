import AppKit
import EchoRendering
import SceneKit
import XCTest

@testable import EchoDesktop

final class SemanticStageViewerTests: XCTestCase {
    func testSemanticSourceLoadsOnceAndCachesAbsentEvidence() async throws {
        var reads = 0
        let source = TextureAtlasSemanticSource {
            reads += 1
            return nil
        }
        XCTAssertEqual(reads, 0)
        let first = try await source.load()
        let second = try await source.load()
        XCTAssertNil(first)
        XCTAssertNil(second)
        XCTAssertEqual(reads, 1)
    }

    func testFaceFlagsDecodeLeastSignificantBitFirst() throws {
        var data = Data()
        append(&data, UInt32(0x3146_4645))
        append(&data, Int32(10))
        data.append(contentsOf: [0b0000_0101, 0b0000_0010])
        let file = try write(data)
        defer { try? FileManager.default.removeItem(at: file) }
        let flags = try FaceFlagsReader().read(file)
        XCTAssertEqual(flags, [true, false, true, false, false, false, false, false, false, true])

        data[4] = 17
        let truncated = try write(data)
        defer { try? FileManager.default.removeItem(at: truncated) }
        XCTAssertThrowsError(try FaceFlagsReader().read(truncated))
    }

    func testCloudGridReadsCellsAndUsesTheMeshAcceptanceRule() throws {
        var data = Data()
        append(&data, Int32(0x3147_5343))
        append(&data, Double(0.5).bitPattern)
        append(&data, Int32(4))
        let origin = key(0, 0, 0)
        record(&data, key: origin, count: 9, vegetation: 0.8, rock: 0.1, multiple: true)
        record(&data, key: key(-2, 1, 3), count: 9, vegetation: 0.8, rock: 0.1, multiple: false)
        record(&data, key: key(1, 1, 1), count: 9, vegetation: 0.1, rock: 0.7, multiple: true)
        record(&data, key: key(2, 2, 2), count: 2, vegetation: 0.1, rock: 0.1, multiple: true)
        let file = try write(data)
        defer { try? FileManager.default.removeItem(at: file) }
        let grid = try CloudSemanticGridReader().read(file)
        XCTAssertEqual(grid.keys.count, 4)
        XCTAssertEqual(grid.label(0), .vegetation)
        XCTAssertEqual(grid.label(1), .mixed, "Single-view vegetation is evidence, not an accepted label")
        XCTAssertEqual(grid.label(2), .rock)
        XCTAssertEqual(grid.label(3), .unknown)
        XCTAssertEqual(grid.centre(0), SIMD3<Float>(0.25, 0.25, 0.25))
        XCTAssertEqual(grid.centre(1), SIMD3<Float>(-0.75, 0.75, 1.75))

        let preview = try CloudSemanticGeometryBuilder().make(grid, limit: 2)
        XCTAssertEqual(preview.displayed, 2)
        XCTAssertEqual(preview.labelCounts[.vegetation], 1, "Counts cover every saved cell, not only displayed ones")
        XCTAssertEqual(preview.labelCounts[.rock], 1)
        let colours = try XCTUnwrap(preview.geometry.sources(for: .color).first)
        XCTAssertEqual(colours.data[12], SemanticLabel.mixed.colour.x)
    }

    func testTexturedFacesAreMatchedBackToReorderedMeshFaces() throws {
        let mesh = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [1, 1, 0]], faces: [[0, 1, 2], [1, 3, 2]], sourceImages: [])
        // Texturing splits seam vertices and emits faces chart by chart.
        let textured = Surface(
            vertices: [[1, 0, 0], [1, 1, 0], [0, 1, 0], [0, 0, 0], [1, 0, 0], [0, 1, 0]],
            faces: [[0, 1, 2], [3, 4, 5]], sourceImages: [])
        XCTAssertEqual(try TextureFaceMatcher().meshFaces(textured: textured, mesh: mesh), [1, 0])
        let other = Surface(vertices: textured.vertices, faces: [[0, 1, 2]], sourceImages: [])
        XCTAssertNil(try TextureFaceMatcher().meshFaces(textured: other, mesh: mesh))
    }

    func testFaceMatchingDoesNotAliasSmallFacesOrReuseDuplicates() throws {
        let mesh = Surface(
            vertices: [[0, 0, 0], [0.00001, 0, 0], [0, 0.00001, 0], [0.00001, 0.00001, 0]],
            faces: [[0, 1, 2], [1, 3, 2]], sourceImages: [])
        XCTAssertEqual(try TextureFaceMatcher().meshFaces(textured: mesh, mesh: mesh), [0, 1])
        let duplicates = Surface(vertices: mesh.vertices, faces: [[0, 1, 2], [2, 1, 0]], sourceImages: [])
        XCTAssertEqual(try TextureFaceMatcher().meshFaces(textured: duplicates, mesh: duplicates), [0, 1])
        XCTAssertNil(try TextureFaceMatcher().meshFaces(textured: duplicates, mesh: mesh))
        let invalid = Surface(vertices: [[Double.infinity, 0, 0]], faces: [[0, 0, 0]], sourceImages: [])
        XCTAssertNil(try TextureFaceMatcher().meshFaces(textured: invalid, mesh: invalid))
    }

    func testAtlasSemanticOverlayReportsEveryClassShare() throws {
        let surface = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [1, 1, 0]], faces: [[0, 1, 2], [1, 3, 2]], sourceImages: [])
        let uvs: [[Double]] = [[0, 0], [1, 0], [0, 1], [1, 1]]
        let overlay = try TextureAtlasSemanticRaster.render(
            surface: surface, uvs: uvs, labels: [.vegetation, .rock], width: 16, height: 16)
        XCTAssertEqual(overlay.fractions[.vegetation], 0.5)
        XCTAssertEqual(overlay.fractions[.rock], 0.5)
        XCTAssertEqual(overlay.fractions[.mixed], 0)
        XCTAssertEqual(overlay.overlay.size, NSSize(width: 16, height: 16))
        XCTAssertThrowsError(
            try TextureAtlasSemanticRaster.render(
                surface: surface, uvs: uvs, labels: [.rock], width: 16, height: 16))
    }

    func testAtlasToolbarShowsAllAvailableModesInOrder() {
        XCTAssertEqual(
            TextureAtlasViewMode.available(semanticsAvailable: true),
            [.atlas, .coverage, .uvs, .coverageUVs, .semantics])
        XCTAssertEqual(
            TextureAtlasViewMode.available(semanticsAvailable: false),
            [.atlas, .coverage, .uvs, .coverageUVs])
    }

    func testMeshTrianglesTakeSavedVegetationThenCloudLabels() throws {
        // Cells of size 1: rock around x = 0.5, accepted vegetation around x = 5.5, nothing near x = 20.
        let grid = CloudSemanticGrid(
            cellSize: 1, keys: [key(0, 0, 0), key(5, 0, 0)], counts: [9, 9], vegetation: [0.1, 0.9],
            rock: [0.8, 0.05], multipleViews: [true, true])
        let surface = Surface(
            vertices: [
                [0.2, 0.2, 0.2], [0.5, 0.5, 0.5], [0.8, 0.2, 0.5],
                [5.2, 0.2, 0.2], [5.5, 0.5, 0.5], [5.8, 0.2, 0.5],
                [20, 0, 0], [20.5, 0, 0], [20, 0.5, 0],
            ],
            faces: [[0, 1, 2], [3, 4, 5], [6, 7, 8], [0, 1, 2]], sourceImages: [])
        let lookup = CloudSemanticLookup(grid: grid)
        let labeller = MeshSemanticLabeller()
        XCTAssertEqual(
            try labeller.labels(surface: surface, lookup: lookup, vegetation: [false, false, false, true]),
            [.rock, .mixed, .unknown, .vegetation], "Cloud vegetation the mesh rejected is shown as mixed")
        XCTAssertEqual(
            try labeller.labels(surface: surface, lookup: lookup, vegetation: nil),
            [.rock, .vegetation, .unknown, .rock])
        XCTAssertThrowsError(try labeller.labels(surface: surface, lookup: lookup, vegetation: [true]))
    }

    func testMeshFaceColoursKeepOneColourPerTriangle() throws {
        let surface = Surface(
            vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0], [1, 1, 0]], faces: [[0, 1, 2], [1, 3, 2]], sourceImages: [])
        let geometry = SurfaceGeometryBuilder().faceColourGeometry(
            surface: surface, colours: [SIMD3(0, 1, 0), SIMD3(1, 1, 1)])
        let colours = try XCTUnwrap(geometry.sources(for: .color).first)
        XCTAssertEqual(colours.vectorCount, 6)
        let firstRed = colours.data.withUnsafeBytes { $0.loadUnaligned(as: Float.self) }
        let firstGreen = colours.data.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: 4, as: Float.self) }
        XCTAssertEqual(firstRed, 0)
        XCTAssertGreaterThan(firstGreen, 0.45)
    }

    private func key(_ x: Int64, _ y: Int64, _ z: Int64) -> Int64 {
        let offset: Int64 = 1 << 20
        return ((x + offset) << 42) | ((y + offset) << 21) | (z + offset)
    }

    private func record(_ data: inout Data, key: Int64, count: Int32, vegetation: Float, rock: Float, multiple: Bool) {
        append(&data, key)
        append(&data, count)
        append(&data, vegetation.bitPattern)
        append(&data, rock.bitPattern)
        data.append(multiple ? 1 : 0)
    }

    private func append<T: FixedWidthInteger>(_ data: inout Data, _ value: T) {
        withUnsafeBytes(of: value.littleEndian) { data.append(contentsOf: $0) }
    }

    private func write(_ data: Data) throws -> URL {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try data.write(to: file)
        return file
    }
}
