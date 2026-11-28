import EchoMobile
import XCTest

final class CaptureStorageTests: XCTestCase {
    func testModelNamesAndBannerPersistAndDeletingRunKeepsOriginalPhotos() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let captures = FileCaptureLibrary(root: root.appendingPathComponent("Captures"), files: .default)
        let reviewRoot = root.appendingPathComponent("Reviews")
        let reviews = FileReviewLibrary(root: reviewRoot, files: .default)
        let storage = CaptureStorageService(captures: captures, reviews: reviews, files: .default)
        let project = try captures.create(name: "Named models")
        let photo = try captures.add(Data([1, 2, 3]), extension: "jpg", to: project)
        let first = try saveRun(project, id: "first", library: reviews)
        let second = try saveRun(project, id: "second", library: reviews)
        let originalReview = try Data(contentsOf: first.directory.appendingPathComponent("review.json"))
        try reviews.rename(first, to: " North face ")
        try reviews.setProjectBanner(first)
        let reopened = FileReviewLibrary(root: reviewRoot, files: .default)
        let named = try XCTUnwrap(reopened.reviews().first { $0.id == first.id })
        XCTAssertEqual(named.title, "North face")
        XCTAssertTrue(named.isProjectBanner)
        XCTAssertEqual(try Data(contentsOf: first.directory.appendingPathComponent("review.json")), originalReview)
        XCTAssertThrowsError(try reviews.rename(first, to: "\n"))
        XCTAssertThrowsError(try reviews.rename(first, to: String(repeating: "x", count: 81)))
        try storage.removeIntermediates(in: project, runID: first.id)
        XCTAssertTrue(FileManager.default.fileExists(atPath: first.modelURL.path))
        XCTAssertEqual(try reopened.reviews().first { $0.id == first.id }?.title, "North face")
        try reviews.setProjectBanner(second)
        XCTAssertEqual(try reopened.reviews().filter(\.isProjectBanner).map(\.id), [second.id])
        try storage.removeRuns(in: project, runID: second.id)
        XCTAssertFalse(FileManager.default.fileExists(atPath: second.directory.path))
        XCTAssertTrue(try reopened.reviews().allSatisfy { !$0.isProjectBanner })
        XCTAssertEqual(try reopened.reviews().map(\.id), [first.id])
        XCTAssertEqual(try Data(contentsOf: photo), Data([1, 2, 3]))
    }

    func testRenameAndCleanupPreserveIdentityOriginalsSettingsAndOtherProjects() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let captures = FileCaptureLibrary(root: root.appendingPathComponent("Captures"), files: .default)
        let reviews = FileReviewLibrary(root: root.appendingPathComponent("Reviews"), files: .default)
        let storage = CaptureStorageService(captures: captures, reviews: reviews, files: .default)
        let first = try captures.create(name: "Original")
        let second = try captures.create(name: "Other")
        let original = Data([1, 2, 3, 4])
        let photo = try captures.add(original, extension: "jpg", to: first)
        var configuration = CaptureProcessingConfiguration()
        configuration.settings = .preset("High")
        try captures.saveProcessingConfiguration(configuration, in: first)
        let renamed = try captures.rename(first, to: " Renamed ")
        XCTAssertEqual(renamed.id, first.id)
        XCTAssertEqual(renamed.created, first.created)
        XCTAssertEqual(renamed.name, "Renamed")
        XCTAssertThrowsError(try captures.rename(first, to: "\n"))
        let firstRun = try saveRun(first, id: "one", library: reviews)
        let secondRun = try saveRun(first, id: "two", library: reviews)
        let otherRun = try saveRun(second, id: "other", library: reviews)
        let before = try storage.summary(for: first)
        XCTAssertEqual(before.photoBytes, 4)
        XCTAssertEqual(before.runs.count, 2)
        XCTAssertEqual(before.intermediateBytes, 20)
        try storage.removeIntermediates(in: first, runID: firstRun.id)
        XCTAssertTrue(FileManager.default.fileExists(atPath: firstRun.modelURL.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: firstRun.directory.appendingPathComponent("stages").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: secondRun.directory.appendingPathComponent("stages").path))
        XCTAssertEqual(try storage.summary(for: first).intermediateBytes, 10)
        XCTAssertThrowsError(try storage.removeRuns(in: first, runID: otherRun.id))
        try storage.removeRuns(in: first, runID: firstRun.id)
        XCTAssertEqual(try storage.summary(for: first).runs.count, 1)
        XCTAssertEqual(try Data(contentsOf: photo), original)
        XCTAssertEqual(try captures.processingConfiguration(in: first), configuration)
        let cache = captures.processingCacheDirectory(for: first)
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        try Data(repeating: 3, count: 123).write(to: cache.appendingPathComponent("checkpoint.bin"))
        XCTAssertEqual(try storage.summary(for: first).processingCacheBytes, 123)
        try storage.removeIntermediates(in: first)
        XCTAssertFalse(FileManager.default.fileExists(atPath: cache.path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: secondRun.modelURL.path))
        XCTAssertEqual(try Data(contentsOf: photo), original)
        try storage.removeProject(first)
        XCTAssertEqual(try captures.projects(), [second])
        XCTAssertEqual(try reviews.reviews().map(\.id), [otherRun.id])
        XCTAssertFalse(FileManager.default.fileExists(atPath: photo.path))
    }

    private func saveRun(_ project: CaptureProject, id: String, library: FileReviewLibrary) throws -> SavedDesktopReview
    {
        let payload: [String: Any] = [
            "version": 1, "projectId": "mobile-" + project.id.uuidString, "projectName": project.name,
            "runId": id, "frame": "local", "georeferenced": false, "cameras": [], "points": [], "photos": [],
            "modelBytes": 12,
        ]
        let review = try JSONDecoder().decode(DesktopReview.self, from: JSONSerialization.data(withJSONObject: payload))
        let saved = try library.save(review)
        try Data(repeating: 1, count: 12).write(to: saved.modelURL)
        let stages = saved.directory.appendingPathComponent("stages")
        try FileManager.default.createDirectory(at: stages, withIntermediateDirectories: true)
        try Data(repeating: 2, count: 10).write(to: stages.appendingPathComponent("depth.png"))
        return saved
    }
}
