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

    func testSummarySkipsPayloadAndCacheInvalidatesChangedFiles() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".json")
        defer { try? FileManager.default.removeItem(at: file) }
        let json = ArtifactJSONReader()
        try Data(
            #"{"storage":"echo-matches-v1","a":"p","b":"q","payload":"missing.bin","pointCount":2,"lineCount":0,"kinds":[]}"#
                .utf8
        ).write(to: file)
        let first: ImagePairSummary = try json.read(file)
        XCTAssertEqual(first.a, "p")
        XCTAssertEqual(first.count, 2)
        XCTAssertThrowsError(try json.read(file) as ImagePair)
        try Data(
            #"{"storage":"echo-matches-v1","a":"replacement","b":"q","payload":"missing.bin","pointCount":0,"lineCount":0,"kinds":[]}"#
                .utf8
        ).write(to: file, options: .atomic)
        let second: ImagePairSummary = try json.read(file)
        XCTAssertEqual(second.a, "replacement")
        XCTAssertEqual(second.count, 0)
        try FileManager.default.removeItem(at: file)
        XCTAssertThrowsError(try json.read(file) as ImagePairSummary)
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
        let features: FeatureSet = try json.read(file)
        print("FEATURE DECODE binary \(Date().timeIntervalSince(beforeFast)) s")
        XCTAssertFalse(features.features.isEmpty)
        XCTAssertTrue(features.features.allSatisfy { $0.descriptorSource != nil })
        XCTAssertEqual(features.features.first?.descriptorCount, features.features.first?.descriptor.count)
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
