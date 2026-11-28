import EchoMobile
import ImageIO
import XCTest

final class ProcessingWorkflowTests: XCTestCase {
    func testMobileTextureCapPreservesHistoricalRunSettings() throws {
        let historical = try JSONDecoder().decode(
            PhoneProcessingSettings.self, from: Data(#"{"textureSize":4096}"#.utf8))
        XCTAssertEqual(historical.textureSize, 4096)
        XCTAssertEqual(historical.boundedForMobileRun().textureSize, 2048)
        for name in ["Low", "Medium", "High", "Ultra", "Detailed"] {
            XCTAssertLessThanOrEqual(PhoneProcessingSettings.preset(name).textureSize, 2048)
        }
    }

    func testSurfaceCompletionDefaultsOnAndCanBeDisabledForObservedOnlyRuns() throws {
        var settings = try JSONDecoder().decode(PhoneProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertTrue(settings.meshCompleteSurface)
        settings.meshCompleteSurface = false
        let restored = try JSONDecoder().decode(PhoneProcessingSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertFalse(restored.meshCompleteSurface)
    }

    func testLocalModeSurvivesPresetsAndQuickModelKeepsAlignmentDetail() throws {
        var settings = PhoneProcessingSettings()
        settings.localReconstruction = true
        settings.applyPreset("Ultra")
        XCTAssertTrue(settings.localReconstruction)
        XCTAssertEqual(settings.qualityName(), "Ultra")
        settings.applyQuickModel()
        XCTAssertTrue(settings.localReconstruction)
        XCTAssertEqual(settings.photoLimit, 150)
        XCTAssertEqual(settings.imageDimension, 1920)
        XCTAssertEqual(settings.featureLimit, 4000)
        XCTAssertEqual(settings.depthWidth, 320)
        XCTAssertEqual(settings.faceLimit, 50000)
        XCTAssertEqual(settings.textureSize, 1024)
        let restored = try JSONDecoder().decode(PhoneProcessingSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertEqual(restored, settings)
        let legacy = try JSONDecoder().decode(PhoneProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(legacy.localReconstruction)
    }

    func testPresetPhotoBudgetsAndNestedSelection() {
        let photos = (0..<141).map { URL(fileURLWithPath: "/photo-\($0).jpg") }
        var previous = Set<URL>()
        XCTAssertEqual(
            ["Low", "Medium", "High", "Ultra"].map { PhoneProcessingSettings.preset($0).photoLimit },
            [40, 75, 110, 150])
        for name in ["Low", "Medium", "High", "Ultra"] {
            let settings = PhoneProcessingSettings.preset(name)
            let chosen = PhotoBudgetSelector.select(photos, budget: settings.photoLimit)
            XCTAssertTrue(previous.isSubset(of: Set(chosen)))
            previous = Set(chosen)
            XCTAssertEqual(chosen.count, min(141, settings.photoLimit))
            XCTAssertEqual(Set(chosen).count, chosen.count)
            XCTAssertEqual(chosen.first, photos.first)
            XCTAssertEqual(chosen.last, photos.last)
        }
        var settings = PhoneProcessingSettings()
        settings.photoLimit = 150
        settings.applyPreset("Low")
        XCTAssertEqual(settings.photoLimit, 40)
        settings.applyPreset("Ultra", stage: "depth")
        XCTAssertEqual(settings.photoLimit, 40)
        XCTAssertEqual(PhotoBudgetSelector.select(photos, budget: 0), [])
        XCTAssertEqual(PhotoBudgetSelector.select([URL](), budget: 50), [])
    }

    func testStageQualityDoesNotChangeOtherStagesAndLegacySettingsDecode() throws {
        var settings = PhoneProcessingSettings()
        settings.photoLimit = 150
        settings.applyPreset("Ultra", stage: "depth")
        XCTAssertEqual(settings.depthWidth, 640)
        XCTAssertEqual(settings.depthRefinementSamples, 9)
        XCTAssertEqual(settings.featureLimit, 1000)
        XCTAssertEqual(settings.textureSize, 1024)
        XCTAssertEqual(settings.qualityName(stage: "depth"), "Ultra")
        XCTAssertEqual(settings.qualityName(), "Custom")
        settings.applyPreset("High")
        XCTAssertEqual(settings.photoLimit, 110)
        XCTAssertEqual(settings.qualityName(), "High")
        settings.bundleIterations = 31
        XCTAssertEqual(settings.qualityName(stage: "alignment"), "Custom")
        let legacy = try JSONDecoder().decode(
            PhoneProcessingSettings.self, from: Data(#"{"photoLimit":150,"depthWidth":480}"#.utf8))
        XCTAssertEqual(legacy.photoLimit, 150)
        XCTAssertEqual(legacy.depthWidth, 480)
        XCTAssertEqual(legacy.textureJpegQuality, 92)
        XCTAssertEqual(
            try JSONDecoder().decode(PhoneProcessingSettings.self, from: JSONEncoder().encode(settings)), settings)
    }

    func testDetailedSettingsAndPolygonPersistWithoutChangingSelection() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Detailed capture")
        var configuration = CaptureProcessingConfiguration()
        configuration.settings = .preset("Detailed")
        configuration.polygon = ProcessingPolygon(vertices: [
            .init(latitude: -36, longitude: 148), .init(latitude: -36, longitude: 149),
            .init(latitude: -37, longitude: 149), .init(latitude: -37, longitude: 148),
        ])
        try library.saveProcessingConfiguration(configuration, in: project)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        XCTAssertEqual(try reopened.processingConfiguration(in: project), configuration)
        XCTAssertEqual(configuration.settings.photoLimit, 150)
        XCTAssertEqual(configuration.settings.depthWidth, 640)
        XCTAssertTrue(configuration.polygon!.contains(latitude: -36.5, longitude: 148.5))
        XCTAssertFalse(configuration.polygon!.contains(latitude: -35, longitude: 148.5))
        XCTAssertTrue(configuration.polygon!.contains(latitude: -36, longitude: 148))
    }

    func testPolygonHandlesDateLineAndRejectsEmptyArea() throws {
        let polygon = ProcessingPolygon(vertices: [
            .init(latitude: 0, longitude: 179.9), .init(latitude: 1, longitude: 179.9),
            .init(latitude: 1, longitude: -179.9), .init(latitude: 0, longitude: -179.9),
        ])
        try polygon.validate()
        XCTAssertTrue(polygon.contains(latitude: 0.5, longitude: 180))
        XCTAssertFalse(polygon.contains(latitude: 0.5, longitude: 170))
        XCTAssertThrowsError(try ProcessingPolygon().validate())
        XCTAssertThrowsError(
            try ProcessingPolygon(vertices: [
                .init(latitude: 0, longitude: 0), .init(latitude: 0, longitude: 1), .init(latitude: 0, longitude: 2),
            ]).validate())
    }

    func testFrustumUsesDesktopYawPitchRollConvention() {
        let down = PhotoLocation(
            latitude: 0, longitude: 0, accuracy: nil, heading: 0, horizontalFieldOfView: 90, pitch: -90, roll: 0,
            verticalFieldOfView: 90)
        let corners = PhotoMapFrustum().corners(location: down, distance: 20)
        XCTAssertEqual(corners.count, 4)
        XCTAssertEqual(corners.map(\.latitude).reduce(0, +), 0, accuracy: 1e-9)
        XCTAssertEqual(corners.map(\.longitude).reduce(0, +), 0, accuracy: 1e-9)
        let north = PhotoLocation(latitude: 0, longitude: 0, accuracy: nil, heading: 0, pitch: 0)
        XCTAssertTrue(PhotoMapFrustum().corners(location: north, distance: 20).allSatisfy { $0.latitude > 0 })
        let east = PhotoLocation(latitude: 0, longitude: 0, accuracy: nil, heading: 90, pitch: 0)
        XCTAssertTrue(PhotoMapFrustum().corners(location: east, distance: 20).allSatisfy { $0.longitude > 0 })
        let unknown = PhotoLocation(latitude: 0, longitude: 0, accuracy: nil, heading: 90)
        XCTAssertTrue(PhotoMapFrustum().corners(location: unknown, distance: 20).isEmpty)
    }

    func testDJIMetadataAndTiltFromRealCaptureWhenAvailable() throws {
        let path = "/Users/matthewrobbins/3d-assets/blue-lake/northern-buttress/photos/DJI_20241208132209_0154_D.JPG"
        guard FileManager.default.fileExists(atPath: path) else {
            throw XCTSkip("Optional real-data fixture is unavailable")
        }
        let url = URL(fileURLWithPath: path)
        let location = try XCTUnwrap(PhotoLocation.read(url))
        XCTAssertEqual(try XCTUnwrap(location.heading), 349.2, accuracy: 0.01)
        XCTAssertNotNil(location.pitch)
        XCTAssertNotNil(location.roll)
        XCTAssertEqual(PhotoMapFrustum().corners(location: location, distance: 20).count, 4)
        let entries = try ImageMetadataReader().read(url)
        XCTAssertTrue(entries.contains { $0.key.contains("GimbalPitchDegree") })
        XCTAssertTrue(entries.contains { $0.key.contains("FocalLength") })
        XCTAssertTrue(entries.contains { $0.key.contains("GPS") })
    }
}
