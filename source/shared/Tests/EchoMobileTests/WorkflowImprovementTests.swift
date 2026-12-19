import EchoTestSupport
import XCTest

@testable import EchoMobile

final class WorkflowImprovementTests: XCTestCase {
    func testQualityRecommendationsDistinguishUnreadableFromBlur() {
        let unreadable = CaptureQualityResult(
            url: URL(fileURLWithPath: "/missing.jpg"), sharpness: 0,
            darkFraction: 0, brightFraction: 0, fingerprint: 0, failure: "Unreadable")
        let recommendations = CaptureRecommendations.photos([unreadable])
        XCTAssertTrue(recommendations.contains { $0.id == "unreadable" })
        XCTAssertFalse(recommendations.contains { $0.id == "blur" })
    }

    func testUndoRedoBranchAndMemoryBudget() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        defer { try? FileManager.default.removeItem(at: source) }
        let original = try MobileMeshReader().read(source)
        let second = MobileMeshEditing.replacing(original, texture: Data([1]))
        let third = MobileMeshEditing.replacing(original, texture: Data([2]))
        var history = MeshEditHistory()
        history.record(original)
        history.record(second)
        XCTAssertEqual(history.undo(current: third)?.texture, second.texture)
        XCTAssertEqual(history.undo(current: second)?.texture, original.texture)
        XCTAssertNil(history.undo(current: original))
        XCTAssertEqual(history.redo(current: original)?.texture, second.texture)
        history.record(second)
        XCTAssertFalse(history.canRedo)
        var bounded = MeshEditHistory(maximumBytes: 0)
        bounded.record(original)
        XCTAssertFalse(bounded.canUndo)
    }

    func testTransformChangesGeometryAndClearsGeographicClaimsInSavedCopy() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer {
            try? FileManager.default.removeItem(at: source)
            try? FileManager.default.removeItem(at: root)
        }
        let original = try MobileMeshReader().read(source)
        let transformed = try MeshTransform.apply(original, scale: 2, yawDegrees: 90)
        XCTAssertEqual(
            MobileMeshInspection(mesh: transformed).surfaceArea,
            MobileMeshInspection(mesh: original).surfaceArea * 4, accuracy: 0.00001)
        XCTAssertThrowsError(try MeshTransform.apply(original, scale: -.infinity, yawDegrees: 0))
        var history = MeshEditHistory()
        history.record(original)
        _ = history.undo(current: transformed, coordinatesChanged: true)
        XCTAssertFalse(history.restoredCoordinatesChanged)
        _ = history.redo(current: original)
        XCTAssertTrue(history.restoredCoordinatesChanged)
        let review = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"Survey","runId":"source","frame":"geographic","georeferenced":true,"cameras":[],"points":[],"photos":[],"modelBytes":0}
                """.utf8))
        let library = FileReviewLibrary(root: root, files: .default)
        let saved = try library.save(review)
        try Data(contentsOf: source).write(to: saved.modelURL)
        let edited = try library.saveEditedModel(
            transformed, source: saved, textureMimeType: "image/png", coordinatesChanged: true)
        XCTAssertFalse(edited.review.georeferenced)
        XCTAssertEqual(edited.review.frame, "local")
        XCTAssertNil(edited.review.quality)
        XCTAssertNil(edited.review.origin)
        XCTAssertTrue(edited.review.cameras.isEmpty)
        XCTAssertEqual(try MobileMeshReader().read(edited.modelURL).positions, transformed.positions)
        XCTAssertTrue(try library.reviews().first { $0.review.runId == "source" }!.review.georeferenced)
    }

    func testLargestComponentRetainsConnectedTrianglesAndTexture() throws {
        let indices: [UInt32] = [0, 1, 2, 2, 1, 3, 4, 5, 6]
        let data = indices.withUnsafeBytes { Data($0) }
        let positions: [Float] = [0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0, 10, 0, 0, 11, 0, 0, 10, 1, 0]
        let mesh = MobileMesh(
            positions: positions.withUnsafeBytes { Data($0) }, textureCoordinates: Data(count: 7 * 8),
            indices: data, texture: Data([1, 2]), vertexCount: 7, triangleCount: 3)
        let cleaned = try MeshComponents.retainingLargest(mesh)
        XCTAssertEqual(cleaned.triangleCount, 2)
        XCTAssertEqual(cleaned.indices, data.prefix(24))
        XCTAssertEqual(cleaned.texture, mesh.texture)
        XCTAssertEqual(cleaned.positions, mesh.positions)
    }
}
