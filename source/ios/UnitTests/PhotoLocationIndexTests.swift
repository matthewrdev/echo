import EchoMobile
import XCTest

@testable import EchoMobileApp

final class PhotoLocationIndexTests: XCTestCase {
    func testRefreshReusesEntriesAndRebuildReplacesThemOnlyOnSuccess() async throws {
        let directory = URL.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let project = UUID()
        let first = directory.appendingPathComponent("one.jpg")
        let second = directory.appendingPathComponent("two.jpg")
        let photos = [first, second]
        for photo in photos { try Data([1]).write(to: photo) }
        let pose = PhotoLocation(latitude: -33, longitude: 151, accuracy: nil, heading: nil)
        let old = PhotoLocationIndex(directory: directory) { _ in nil }
        _ = await old.refresh(project: project, photos: photos)
        let index = PhotoLocationIndex(directory: directory) { $0 == first ? pose : nil }
        let incremental = try await index.synchronize(project: project, photos: photos, rebuild: false)
        XCTAssertTrue(incremental.isEmpty)
        let rebuilt = try await index.synchronize(project: project, photos: photos, rebuild: true)
        XCTAssertEqual(rebuilt.map(\.location), [pose])
        let summary = try await index.summary(project: project)
        XCTAssertEqual(summary?.count, 2)
        XCTAssertEqual(summary?.located, 1)
        XCTAssertEqual(summary?.latitude, -33 ... -33)
        XCTAssertEqual(summary?.longitude, 151...151)
        XCTAssertNotNil(summary?.refreshed)
        XCTAssertGreaterThan(summary?.bytes ?? 0, 0)
        try FileManager.default.removeItem(at: second)
        do {
            _ = try await old.synchronize(project: project, photos: photos, rebuild: true)
            XCTFail("A missing original must interrupt the rebuild")
        } catch {
            let previous = try await index.summary(project: project)
            XCTAssertEqual(previous?.located, 1)
            XCTAssertEqual(previous?.refreshed, summary?.refreshed)
        }
    }

    func testPersistenceInvalidationAndRemoval() async throws {
        let directory = URL.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let project = UUID()
        let first = directory.appendingPathComponent("first.jpg")
        let second = directory.appendingPathComponent("second.jpg")
        try Data([1]).write(to: first)
        try Data([2]).write(to: second)
        let pose = PhotoLocation(
            latitude: -33, longitude: 151, accuracy: 3, heading: 0, horizontalFieldOfView: 60,
            pitch: 12, roll: -2, verticalFieldOfView: 41, altitude: -1)
        let index = PhotoLocationIndex(directory: directory) { $0 == first ? pose : nil }
        let original = await index.refresh(project: project, photos: [first, second])
        XCTAssertEqual(original, [LocatedPhoto(url: first, location: pose)])

        let reopened = PhotoLocationIndex(directory: directory) { url in
            XCTFail("Unexpected metadata read for \(url)")
            return nil
        }
        let cached = await reopened.refresh(project: project, photos: [first, second])
        XCTAssertEqual(cached, original)

        try Data([3, 4]).write(to: second)
        let changed = PhotoLocationIndex(directory: directory) { _ in pose }
        let inserted = await changed.insert(project: project, photo: second)
        XCTAssertEqual(inserted?.location, pose)
        let both = await reopened.refresh(project: project, photos: [second, first])
        XCTAssertEqual(both.map(\.url), [second, first])

        _ = await index.refresh(project: project, photos: [first])
        let pruned = await index.refresh(project: project, photos: [first, second])
        XCTAssertEqual(pruned, original)
        await index.remove(project: project)
        let empty = PhotoLocationIndex(directory: directory) { _ in nil }
        let removed = await empty.refresh(project: project, photos: [first])
        XCTAssertTrue(removed.isEmpty)
    }
}
