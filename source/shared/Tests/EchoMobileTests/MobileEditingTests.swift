import EchoMobile
import EchoTestSupport
import XCTest

final class MobileEditingTests: XCTestCase {
    func testMeasurementsCropAndExportRoundTrip() throws {
        let source = try GlbAssetFixture().make(textureSource: 1)
        let output = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".glb")
        defer {
            try? FileManager.default.removeItem(at: source)
            try? FileManager.default.removeItem(at: output)
        }
        let mesh = try MobileMeshReader().read(source)
        let inspection = MobileMeshInspection(mesh: mesh)
        XCTAssertEqual(inspection.surfaceArea, 0.5, accuracy: 0.00001)
        XCTAssertEqual(inspection.bounds.size, SIMD3(1, 1, 0))
        let cropped = try MobileMeshEditing.crop(mesh, bounds: inspection.bounds)
        XCTAssertEqual(cropped.indices, mesh.indices)
        XCTAssertThrowsError(
            try MobileMeshEditing.crop(mesh, bounds: MobileMeshBounds(minimum: .zero, maximum: SIMD3(0.5, 0.5, 0.5))))
        try MobileMeshEncoder().encode(cropped, sourceBytes: Data(contentsOf: source), textureMimeType: "image/png")
            .write(to: output)
        let reopened = try MobileMeshReader().read(output)
        XCTAssertEqual(reopened.indices, mesh.indices)
        XCTAssertEqual(reopened.positions, mesh.positions)
        XCTAssertEqual(reopened.textureCoordinates, mesh.textureCoordinates)
        XCTAssertEqual(reopened.texture, mesh.texture)
        XCTAssertEqual(MobileMeshEditing.normals(mesh).count, mesh.vertexCount * 12)
        let encoded = try Data(contentsOf: output)
        let length = encoded.withUnsafeBytes {
            Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)))
        }
        let root = try XCTUnwrap(
            JSONSerialization.jsonObject(with: encoded.subdata(in: 20..<(20 + length))) as? [String: Any])
        let material = try XCTUnwrap((root["materials"] as? [[String: Any]])?.first)
        XCTAssertNotNil((material["extensions"] as? [String: Any])?["KHR_materials_unlit"], "Edited models stay unlit")
        XCTAssertEqual(root["extensionsUsed"] as? [String], ["KHR_materials_unlit"])
        let primitives = (root["meshes"] as? [[String: Any]])?.first?["primitives"] as? [[String: Any]]
        let normal = try XCTUnwrap((primitives?.first?["attributes"] as? [String: Int])?["NORMAL"])
        let accessors = try XCTUnwrap(root["accessors"] as? [[String: Any]])
        let views = try XCTUnwrap(root["bufferViews"] as? [[String: Any]])
        let view = views[try XCTUnwrap(accessors[normal]["bufferView"] as? Int)]
        let start = 28 + length + (try XCTUnwrap(view["byteOffset"] as? Int))
        XCTAssertEqual(
            encoded.subdata(in: start..<(start + mesh.vertexCount * 12)), MobileMeshEditing.normals(mesh),
            "Edited models keep their vertex normals")
    }

    func testPendingJobSurvivesReopenAndRejectsMissingPhotos() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let captures = FileCaptureLibrary(root: root, files: .default)
        let project = try captures.create(name: "Recovery")
        let photo = try captures.add(Data([1, 2, 3]), extension: "jpg", to: project)
        var settings = PhoneProcessingSettings()
        settings.depthWidth = 640
        let job = PendingProcessingJob(
            projectID: project.id, photos: [photo], target: "depth", settings: settings,
            polygon: nil, finalRefinement: false)
        let store = FileProcessingJobStore(captures: captures, files: .default)
        try store.save(job, project: project)
        let reopened = FileProcessingJobStore(captures: captures, files: .default)
        let loaded = try XCTUnwrap(reopened.load(project))
        XCTAssertEqual(loaded.target, "depth")
        XCTAssertEqual(loaded.settings.depthWidth, 640)
        XCTAssertEqual(try loaded.resolve(photos: [photo], projectID: project.id), [photo])
        XCTAssertThrowsError(try loaded.resolve(photos: [], projectID: project.id))
        XCTAssertThrowsError(try loaded.resolve(photos: [photo], projectID: UUID()))
        try reopened.remove(project)
        XCTAssertNil(try store.load(project))
    }

    func testPortraitCameraFitKeepsBoundingSphereInsideBothAxes() {
        for aspect in [0.4, 0.75, 1, 2.2] {
            let radius = 3.0
            let distance = ReviewCameraFraming.distance(radius: radius, aspectRatio: aspect, verticalFieldOfView: 60)
            let angularRadius = asin(radius / distance)
            XCTAssertLessThan(angularRadius, Double.pi / 6)
            XCTAssertLessThan(angularRadius, atan(tan(Double.pi / 6) * aspect))
        }
    }

    func testGeographicTransformRoundTrip() {
        let origin = MobileGeographicOrigin(
            latitude: -33.8, longitude: 151.2, altitude: 80,
            altitudeDatum: "ellipsoid", uncertaintyMetres: 10)
        let transform = MobileGeographicTransform(origin: origin)
        let geographic = transform.geographic([120, 25, -75])
        let restored = transform.local(geographic)
        XCTAssertEqual(restored.x, 120, accuracy: 0.001)
        XCTAssertEqual(restored.y, 25, accuracy: 0.001)
        XCTAssertEqual(restored.z, -75, accuracy: 0.001)
    }
}
