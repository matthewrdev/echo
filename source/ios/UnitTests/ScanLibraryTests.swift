import EchoMobile
import SceneKit
import XCTest

@testable import EchoMobileApp

@MainActor
final class ScanLibraryTests: XCTestCase {
    func testSavedScanRendersAwayFromWorldOrigin() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = ScanLibrary(root: root, files: .default)
        _ = try await library.list()
        var scan = LiDARScan(photos: [])
        try scan.append(
            vertices: [[10, 2, 0], [11, 2, 0], [10, 3, 0]], corners: [0, 1, 2], transform: matrix_identity_float4x4)
        try await library.save(scan)
        let files = try await library.list()
        let file = try XCTUnwrap(files.first)
        let glb = try await library.export(file)
        defer { try? FileManager.default.removeItem(at: glb) }
        let mesh = try MobileMeshReader().read(glb)
        let scene = ScanPreviewScene.make(mesh: mesh, normalData: MobileMeshEditing.normals(mesh))
        let camera = try XCTUnwrap(scene.rootNode.childNode(withName: "scan-camera", recursively: false))
        XCTAssertEqual(camera.position.x, 10.5, accuracy: 0.01)
        let renderer = SCNRenderer(device: MTLCreateSystemDefaultDevice(), options: nil)
        renderer.scene = scene
        renderer.pointOfView = camera
        renderer.autoenablesDefaultLighting = true
        scene.background.contents = UIColor.black
        let image = renderer.snapshot(atTime: 0, with: CGSize(width: 192, height: 192), antialiasingMode: .none)
        let bitmap = try XCTUnwrap(image.cgImage)
        let context = try XCTUnwrap(
            CGContext(
                data: nil, width: 64, height: 64, bitsPerComponent: 8, bytesPerRow: 64,
                space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue))
        context.draw(bitmap, in: CGRect(x: 0, y: 0, width: 64, height: 64))
        let pixels = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
        XCTAssertTrue((0..<4096).contains { pixels[$0] > 10 })
        try await library.remove(file)
        let remaining = try await library.list()
        XCTAssertTrue(remaining.isEmpty)
    }
}
