import EchoRendering
import Foundation
import XCTest

@testable import EchoDesktop

final class ArtifactJSONReaderTests: XCTestCase {
    func testRejectsMissingBuffersAndPathsOutsideTextureFolder() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let file = directory.appendingPathComponent("texture.json")
        let reader = ArtifactJSONReader()
        for mesh in ["../other/mesh.json", "..", ""] {
            try BinaryArtifactFixture.write(file, value: ["meshFile": mesh, "size": 8, "uvs": [[0, 0]]])
            XCTAssertThrowsError(try reader.read(file) as TextureArtifact)
        }
        try Data(#"{"size":8,"meshFile":"mesh.json","uvsFile":"missing.json"}"#.utf8).write(to: file)
        XCTAssertThrowsError(try reader.read(file) as TextureArtifact)
    }

    func testTextureCacheTracksBothCoordinateHeaderAndBuffer() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let file = root.appendingPathComponent("texture.json")
        let reader = ArtifactJSONReader()
        try BinaryArtifactFixture.write(file, value: ["meshFile": "mesh.json", "size": 8, "uvs": [[0, 1]]])
        let texture: TextureArtifact = try reader.read(file)
        XCTAssertEqual(texture.uvs, [[0, 1]])
        let coordinates = root.appendingPathComponent(texture.uvsFile)
        let header = try JSONDecoder().decode(BulkArtifactHeader.self, from: Data(contentsOf: coordinates))
        let buffer = root.appendingPathComponent(try XCTUnwrap(header.buffers["uvs"]))
        let original = try Data(contentsOf: buffer)
        try FileManager.default.removeItem(at: buffer)
        XCTAssertThrowsError(try reader.read(file) as TextureArtifact)
        try original.write(to: buffer)
        XCTAssertEqual((try reader.read(file) as TextureArtifact).uvs, [[0, 1]])
        try FileManager.default.removeItem(at: coordinates)
        XCTAssertThrowsError(try reader.read(file) as TextureArtifact)
    }

    func testPairCacheInvalidatesReplacedAndRemovedCheckpoints() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let fixture = MatchingArtifactFixture()
        let reader = ArtifactJSONReader()
        let file = root.appendingPathComponent("test/pair.json")
        try fixture.writePair(root: root, artifact: "test", a: "p", b: "q")
        let first = try reader.pair(file)
        XCTAssertEqual(first.a, "p")
        XCTAssertEqual(first.matches.first?.geometricInlier, true)
        try fixture.writePair(root: root, artifact: "test", a: "replacement", b: "q")
        XCTAssertEqual(try reader.pair(file).a, "replacement")
        let payload = root.appendingPathComponent("test/pair.bin")
        let original = try Data(contentsOf: payload)
        let date = try XCTUnwrap(payload.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate)
        try Data(repeating: 0, count: original.count).write(to: payload, options: .atomic)
        try FileManager.default.setAttributes([.modificationDate: date], ofItemAtPath: payload.path)
        XCTAssertThrowsError(try reader.pair(file))
        try original.write(to: payload, options: .atomic)
        XCTAssertEqual(try reader.pair(file).matches.count, 1)
        try FileManager.default.removeItem(at: payload)
        XCTAssertThrowsError(try reader.pair(file))
        try FileManager.default.removeItem(at: file)
        XCTAssertThrowsError(try reader.pair(file))
    }

    func testSavedProjectBulkDecoderParityAndTimings() async throws {
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_TEST_PROJECT"], let id = environment["ECHO_TEST_RUN"] else {
            throw XCTSkip("Saved reconstruction fixture unavailable")
        }
        let root = URL(fileURLWithPath: path)
        let json = ArtifactJSONReader()
        let run = try await SavedRunFixture.read(root, id: id)
        let sceneFile = root.appendingPathComponent(try XCTUnwrap(run.artifacts["alignment"])).appendingPathComponent(
            "scene.json")
        let fastStart = Date()
        let actual: ReconstructionScene = try json.read(sceneFile)
        let cachedStart = Date()
        let cached: ReconstructionScene = try json.read(sceneFile)
        print(
            "SCENE DECODE binary \(cachedStart.timeIntervalSince(fastStart)) s, cached \(Date().timeIntervalSince(cachedStart)) s"
        )
        let metadata: ReconstructionMetadata = try json.read(sceneFile)
        XCTAssertEqual(actual.cameras.map(\.imageId), metadata.cameras.map(\.imageId))
        XCTAssertGreaterThan(actual.points.count, 0)
        XCTAssertEqual(cached.points.map(\.position), actual.points.map(\.position))
        let featuresFolder = root.appendingPathComponent(try XCTUnwrap(run.artifacts["features"]))
        let units: [String: String] = try json.read(featuresFolder.appendingPathComponent("units.json"))
        let file = root.appendingPathComponent(try XCTUnwrap(units.sorted { $0.key < $1.key }.first?.value))
            .appendingPathComponent("features.json")
        let beforeFast = Date()
        let features = try json.features(file)
        print("FEATURE DECODE binary \(Date().timeIntervalSince(beforeFast)) s")
        XCTAssertFalse(features.features.isEmpty)
        XCTAssertEqual(features.features.first?.descriptor.count, features.features.first?.descriptor.values.count)
        let indexer = FeatureMatchIndexer(json: json)
        let firstStart = Date()
        let first = try indexer.read(root: root, run: run, features: features)
        let secondStart = Date()
        let second = try indexer.read(root: root, run: run, features: features)
        print(
            "FEATURE LINKS first \(secondStart.timeIntervalSince(firstStart)) s, cached \(Date().timeIntervalSince(secondStart)) s; \(first.count) links"
        )
        XCTAssertEqual(first.count, second.count)
    }
}
