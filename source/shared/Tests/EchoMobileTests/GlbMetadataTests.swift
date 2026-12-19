import EchoTestSupport
import Foundation
import XCTest

@testable import EchoMobile

final class GlbMetadataTests: XCTestCase {
    func testOptionalMetadataPreservesModelAndOtherExtras() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let bytes = try withThirdPartyExtras(Data(contentsOf: source))
        let review = try review(geographic: true, datum: "WGS84 ellipsoid")
        let metadata = EchoGlbMetadata(review: review)
        XCTAssertTrue(metadata.scaleKnown)
        XCTAssertTrue(metadata.absoluteElevationKnown)
        let matrix = try XCTUnwrap(metadata.localToEcefRowMajor)
        XCTAssertEqual(matrix.count, 16)
        XCTAssertEqual(matrix[3], 6_378_147, accuracy: 0.000001)
        XCTAssertEqual(matrix[1], 1)
        let encoded = try GlbMetadataDocument.replacing(in: bytes, metadata: metadata)
        let root = try json(encoded)
        let extras = try XCTUnwrap(root["extras"] as? [String: Any])
        let echo = try XCTUnwrap(extras["echo"] as? [String: Any])
        XCTAssertEqual(echo["format"] as? String, "echo-model-metadata")
        XCTAssertEqual(echo["schemaVersion"] as? Int, 1)
        XCTAssertEqual(payload(bytes), payload(encoded))
        let clean = try GlbMetadataDocument.replacing(in: encoded, metadata: nil)
        XCTAssertEqual((try json(clean)["extras"] as? [String: Any])?["vendor"] as? String, "retained")
        XCTAssertEqual(payload(bytes), payload(clean))
        XCTAssertEqual(try GlbMetadataDocument.replacing(in: bytes, metadata: nil), bytes)
        var invalid = bytes
        invalid[0] = 0
        XCTAssertThrowsError(try GlbMetadataDocument.replacing(in: invalid, metadata: metadata))
    }

    func testUnknownScaleAndHeightStayUnknownAndExportsPreserveSource() throws {
        let local = EchoGlbMetadata(review: try review(geographic: false, datum: "unknown"))
        XCTAssertFalse(local.scaleKnown)
        XCTAssertFalse(local.georeferenced)
        XCTAssertNil(local.origin)
        let uncertain = EchoGlbMetadata(review: try review(geographic: true, datum: "unknown"))
        XCTAssertTrue(uncertain.georeferenced)
        XCTAssertFalse(uncertain.absoluteElevationKnown)
        XCTAssertNil(uncertain.localToEcefRowMajor)
        let source = try GlbAssetFixture().make(textureSource: 1)
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer {
            try? FileManager.default.removeItem(at: source)
            try? FileManager.default.removeItem(at: root)
        }
        let library = FileReviewLibrary(root: root, files: .default)
        let saved = try library.save(try review(geographic: true, datum: "WGS84 ellipsoid"))
        let bytes = try Data(contentsOf: source)
        try bytes.write(to: saved.modelURL)
        let output = try library.exportModel(saved, includeMetadata: true)
        defer { try? FileManager.default.removeItem(at: output.deletingLastPathComponent()) }
        XCTAssertEqual(try Data(contentsOf: saved.modelURL), bytes)
        let original = try MobileMeshReader().read(source)
        let exported = try MobileMeshReader().read(output)
        XCTAssertEqual(original.positions, exported.positions)
        XCTAssertEqual(original.texture, exported.texture)
        let edited = try MobileMeshEncoder().encode(
            exported, sourceBytes: Data(contentsOf: output), textureMimeType: "image/png")
        XCTAssertNil(
            (try json(edited)["extras"] as? [String: Any])?["echo"], "Geometry edits invalidate embedded metadata")
    }

    func testSelectedGroupsOmitLocationAndIdentifiersWithoutChangingGeometry() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let bytes = try Data(contentsOf: source)
        let metadata = EchoGlbMetadata(review: try review(geographic: true, datum: "WGS84 ellipsoid"))
        let encoded = try GlbMetadataDocument.replacing(in: bytes, metadata: metadata, groups: [.quality])
        let extras = try XCTUnwrap(try json(encoded)["extras"] as? [String: Any])
        let echo = try XCTUnwrap(extras["echo"] as? [String: Any])
        XCTAssertEqual(Set(echo.keys), ["format", "schemaVersion", "quality"])
        XCTAssertEqual(payload(bytes), payload(encoded))
        let preview = try GlbMetadataDocument.preview(in: bytes, metadata: metadata)
        let values = EchoGlbMetadataGroup.quality.values(in: preview)
        XCTAssertEqual(
            (values["quality"] as? [String: Any])?["triangleCount"] as? Int,
            (echo["quality"] as? [String: Any])?["triangleCount"] as? Int)
        XCTAssertFalse(EchoGlbMetadataGroup.placement.values(in: preview).isEmpty)
    }

    private func withThirdPartyExtras(_ bytes: Data) throws -> Data {
        var root = try json(bytes)
        root["extras"] = ["vendor": "retained"]
        var encoded = try JSONSerialization.data(withJSONObject: root)
        while !encoded.count.isMultiple(of: 4) { encoded.append(32) }
        let binary = payload(bytes)
        var result = Data()
        for value in [
            UInt32(0x4654_6c67), 2, UInt32(20 + encoded.count + binary.count), UInt32(encoded.count), 0x4e4f_534a,
        ] {
            var little = value.littleEndian
            withUnsafeBytes(of: &little) { result.append(contentsOf: $0) }
        }
        result.append(encoded)
        result.append(binary)
        return result
    }

    private func review(geographic: Bool, datum: String) throws -> DesktopReview {
        try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"Sample","runId":"r","frame":"\(geographic ? "geographic" : "local-arbitrary")","georeferenced":\(geographic),"origin":{"latitude":0,"longitude":0,"altitude":10,"altitudeDatum":"\(datum)","uncertaintyMetres":10},"cameras":[],"points":[],"photos":[],"modelBytes":0}
                """.utf8))
    }

    private func json(_ bytes: Data) throws -> [String: Any] {
        let count = bytes.withUnsafeBytes {
            Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)))
        }
        return try XCTUnwrap(JSONSerialization.jsonObject(with: bytes.subdata(in: 20..<(20 + count))) as? [String: Any])
    }

    private func payload(_ bytes: Data) -> Data {
        let count = bytes.withUnsafeBytes {
            Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)))
        }
        return bytes.suffix(from: 20 + count)
    }
}
