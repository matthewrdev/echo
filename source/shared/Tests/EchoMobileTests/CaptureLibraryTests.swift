import EchoMobile
import XCTest

final class CaptureLibraryTests: XCTestCase {
    func testLowerPresetPersistsWithPhotoBudgetAndPreservesPolygonAndStageSelections() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Preset persistence")
        for index in 0..<80 { _ = try library.add(Data([0xff, 0xd8, UInt8(index)]), extension: "jpg", to: project) }
        var configuration = CaptureProcessingConfiguration()
        configuration.settings = .preset("Ultra")
        configuration.polygon = ProcessingPolygon(vertices: [
            .init(latitude: -36, longitude: 148), .init(latitude: -36, longitude: 149),
            .init(latitude: -37, longitude: 149), .init(latitude: -37, longitude: 148),
        ])
        try library.saveProcessingConfiguration(configuration, in: project)
        try library.savePreviewSelection(library.photos(in: project), in: project)

        configuration.settings.applyPreset("Low")
        try library.saveProcessingSettings(configuration.settings, in: project)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        let restored = try reopened.processingConfiguration(in: project)
        XCTAssertEqual(restored.settings.qualityName(), "Low")
        XCTAssertEqual(restored.settings.photoLimit, 40)
        XCTAssertEqual(restored.polygon, configuration.polygon)
        XCTAssertEqual(try reopened.previewSelection(in: project).count, 40)
        XCTAssertEqual(try reopened.photos(in: project).count, 80)

        let customSelection = Array(try reopened.photos(in: project).prefix(10))
        try reopened.savePreviewSelection(customSelection, in: project)
        var settings = restored.settings
        settings.applyPreset("High", stage: "depth")
        try reopened.saveProcessingSettings(settings, in: project)
        XCTAssertEqual(try library.processingConfiguration(in: project).settings, settings)
        XCTAssertEqual(try library.previewSelection(in: project), customSelection)
        XCTAssertEqual(try library.processingConfiguration(in: project).polygon, configuration.polygon)
    }

    func testGroupsPersistAcrossImportsAndBatchDeletionValidatesAllFilesFirst() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Groups")
        let first = try library.add(Data([1]), extension: "jpg", to: project)
        let second = try library.add(Data([2]), extension: "jpg", to: project)
        let third = try library.add(Data([3]), extension: "jpg", to: project)
        let photos = [first, second, third]
        try library.savePreviewSelection(photos, in: project)
        var groups = try library.photoGroups(in: project)
        XCTAssertEqual(groups.sections(for: photos).first?.photos, photos)
        groups.include([first, second], in: "Local")
        let hash = first.deletingPathExtension().lastPathComponent.suffix(64)
        let data = Data(
            """
            {"id":"1","name":"test.jpg","sha256":"\(hash)","sets":["Flight","Local"],"extension":"jpg","bytes":1}
            """.utf8)
        groups.merge(try JSONDecoder().decode(DesktopOriginalPhoto.self, from: data))
        try library.savePhotoGroups(groups, in: project)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        let sections = try reopened.photoGroups(in: project).sections(for: photos)
        XCTAssertEqual(sections.map(\.name), ["Flight", "Local", nil])
        XCTAssertEqual(sections.map(\.photos), [[first], [first, second], [third]])
        let other = try library.create(name: "Other")
        let outside = try library.add(Data([4]), extension: "jpg", to: other)
        XCTAssertThrowsError(try reopened.removePhotos([first, outside], from: project))
        XCTAssertEqual(try reopened.photos(in: project), photos)
        XCTAssertEqual(try reopened.photoGroups(in: project), groups)
        try reopened.removePhotos([first, second], from: project)
        XCTAssertEqual(try reopened.photos(in: project), [third])
        XCTAssertEqual(try reopened.previewSelection(in: project), [third])
        XCTAssertEqual(try reopened.photoGroups(in: project), CapturePhotoGroups())
    }

    func testPhotoDeletionUpdatesSelectionAndPreservesOtherOriginalsAndRuns() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Delete one photo")
        let first = try library.add(Data([1]), extension: "jpg", to: project)
        let second = try library.add(Data([2]), extension: "jpg", to: project)
        try library.savePreviewSelection([first, second], in: project)
        let preview = library.previewURL(for: project)
        try Data([3]).write(to: preview)
        let savedRun = root.appendingPathComponent("saved-model.glb")
        try Data([4]).write(to: savedRun)
        try library.removePhoto(first, from: project)
        XCTAssertEqual(try library.photos(in: project), [second])
        XCTAssertEqual(try library.previewSelection(in: project), [second])
        XCTAssertFalse(FileManager.default.fileExists(atPath: first.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: preview.path))
        XCTAssertEqual(try Data(contentsOf: savedRun), Data([4]))
        let other = try library.create(name: "Other project")
        let outside = try library.add(Data([5]), extension: "jpg", to: other)
        XCTAssertThrowsError(try library.removePhoto(outside, from: project))
        XCTAssertTrue(FileManager.default.fileExists(atPath: outside.path))
        let link = library.imagesDirectory(for: project).appendingPathComponent("linked.jpg")
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: outside)
        XCTAssertThrowsError(try library.removePhoto(link, from: project))
        XCTAssertTrue(FileManager.default.fileExists(atPath: outside.path))
    }

    func testLargeCaptureUsesPersistedProcessingSubsetWithoutDroppingOriginals() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Large field capture")
        for index in 0..<80 { _ = try library.add(Data([0xff, 0xd8, UInt8(index)]), extension: "jpg", to: project) }
        let photos = try library.photos(in: project)
        XCTAssertEqual(photos.count, 80)
        XCTAssertEqual(try library.previewSelection(in: project).count, 40)
        let selected = Array(photos[35..<65])
        try library.savePreviewSelection(selected, in: project)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        XCTAssertEqual(try reopened.previewSelection(in: project), selected)
        XCTAssertEqual(try reopened.photos(in: project).count, 80)
        try library.savePreviewSelection(Array(photos.prefix(70)), in: project)
        XCTAssertEqual(try reopened.previewSelection(in: project).count, 70)
        try library.savePreviewSelection([], in: project)
        XCTAssertEqual(try reopened.previewSelection(in: project), [])
    }

    func testOriginalsSurviveReloadAndRetryDoesNotDuplicatePhotos() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "  Field capture  ")
        let original = Data([0xff, 0xd8, 1, 2, 3])
        let first = try library.add(original, extension: "jpg", to: project)
        let second = try library.add(original, extension: "jpg", to: project)
        XCTAssertEqual(first.lastPathComponent, second.lastPathComponent)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        XCTAssertEqual(try reopened.projects(), [project])
        XCTAssertEqual(project.name, "Field capture")
        XCTAssertEqual(try reopened.photos(in: project).map(\.lastPathComponent), [first.lastPathComponent])
        XCTAssertEqual(try Data(contentsOf: first), original)
        XCTAssertThrowsError(try library.add(original, extension: "../../outside", to: project))
        XCTAssertThrowsError(try library.create(name: " "))
    }

    func testAddingPhotoInvalidatesPreviewButDuplicateDoesNot() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Object")
        _ = try library.add(Data([1]), extension: "jpg", to: project)
        let preview = library.previewURL(for: project)
        try Data([9]).write(to: preview)
        _ = try library.add(Data([1]), extension: "jpg", to: project)
        XCTAssertTrue(FileManager.default.fileExists(atPath: preview.path))
        _ = try library.add(Data([2]), extension: "jpg", to: project)
        XCTAssertFalse(FileManager.default.fileExists(atPath: preview.path))
    }
}
