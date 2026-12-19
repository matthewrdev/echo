import XCTest
import simd

@testable import EchoMobile

final class LiDARScanTests: XCTestCase {
    func testTransformedAnchorsAndAlignedPhotosExportWithoutOverwriting() throws {
        let files = FileManager.default
        let directory = files.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try files.createDirectory(at: directory, withIntermediateDirectories: false)
        defer { try? files.removeItem(at: directory) }
        var transform = matrix_identity_float4x4
        transform.columns.3 = SIMD4(2, 4, 6, 1)
        let photo = ScanPhoto(
            cameraToWorld: transform, intrinsics: matrix_identity_float3x3, jpeg: Data([0xff, 0xd8, 0xff, 0xd9]))
        var scan = LiDARScan(photos: [photo])
        for pose in [matrix_identity_float4x4, transform] {
            try scan.append(vertices: [.zero, [1, 0, 0], [0, 1, 0]], corners: [0, 1, 2], transform: pose)
        }
        let archive = ScanArchive(files: files)
        let url = directory.appendingPathComponent("test.echoscan")
        try archive.save(scan, to: url)
        let loaded = try archive.load(url)
        XCTAssertEqual(loaded.photos.first?.cameraToWorld[12], 2)
        let output = directory.appendingPathComponent("output")
        try archive.export(loaded, into: output)
        XCTAssertThrowsError(try archive.export(loaded, into: output))
        let mesh = try MobileMeshReader().read(output.appendingPathComponent("model.glb"))
        XCTAssertEqual(mesh.triangleCount, 2)
        XCTAssertEqual(MobileMeshEditing.vertices(mesh)[3], [2, 4, 6])
        XCTAssertEqual(mesh.indices.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self) }, 3)
        XCTAssertEqual(try Data(contentsOf: output.appendingPathComponent("image-001.jpg")), photo.jpeg)
    }

    func testInvalidCornersAreRejected() {
        var scan = LiDARScan(photos: [])
        XCTAssertThrowsError(
            try scan.append(vertices: [.zero], corners: [0, 1, 0], transform: matrix_identity_float4x4))
        XCTAssertThrowsError(try scan.model())
    }
}
