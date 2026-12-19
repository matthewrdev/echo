import EchoMobile
import EchoTestSupport
import XCTest

final class MobileMeshTests: XCTestCase {
    func testEchoModelAndTruncatedBuffers() throws {
        let url = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: url) }
        let reader = MobileMeshReader()
        let mesh = try reader.read(url)
        XCTAssertEqual(mesh.vertexCount, 3)
        XCTAssertEqual(mesh.triangleCount, 1)
        XCTAssertEqual(mesh.textureCoordinates.count, 24)
        var bytes = try Data(contentsOf: url)
        bytes.removeLast()
        try bytes.write(to: url)
        XCTAssertThrowsError(try reader.read(url))
        try Data([0, 1, 2]).write(to: url)
        XCTAssertThrowsError(try reader.read(url))
    }

    func testInvalidTextureReferenceIsRejected() throws {
        let url = try GlbAssetFixture().make(textureSource: 999)
        defer { try? FileManager.default.removeItem(at: url) }
        XCTAssertThrowsError(try MobileMeshReader().read(url))
    }
}
