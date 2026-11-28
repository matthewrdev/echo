import EchoMobile
import XCTest

final class ProcessingExecutionTests: XCTestCase {
    func testSavingReviewRetainsActualGPUExecutionAndReadsLegacyResults() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        var payload: [String: Any] = [
            "version": 1, "projectId": "mobile-test", "projectName": "GPU validation", "runId": "run",
            "frame": "local", "georeferenced": false, "cameras": [], "photos": [], "points": [], "modelBytes": 0,
        ]
        let legacy = try JSONDecoder().decode(
            DesktopReview.self, from: JSONSerialization.data(withJSONObject: payload))
        XCTAssertNil(legacy.gpuOperations)
        payload["algorithmVersion"] = 7
        payload["reuse"] = ["featurePhotos": 14, "matchedPairs": 90, "depthMaps": 14, "alignment": "reused"]
        payload["cameras"] = [
            [
                "imageId": "a", "centre": [0, 0, 0], "rotation": [1, 0, 0, 0, 1, 0, 0, 0, 1],
                "focalPixels": 1360.25, "source": "visual registration",
            ]
        ]
        payload["gpuOperations"] = ["Matching", "Depth"]
        payload["gpuDevices"] = ["Apple GPU"]
        payload["gpuMilliseconds"] = 125.5
        payload["depthExecutions"] = [
            [
                "component": "stereo-depth-search", "requestedBackend": "auto", "actualBackend": "metal",
                "levelWidth": 320, "acceleratedSearches": 9000, "cpuSearches": 0,
                "validatedSearches": 0, "correctedSearches": 0,
            ]
        ]
        let review = try JSONDecoder().decode(
            DesktopReview.self, from: JSONSerialization.data(withJSONObject: payload))
        let library = FileReviewLibrary(root: root, files: .default)
        _ = try library.save(review)
        let restored = try XCTUnwrap(library.reviews().first?.review)
        XCTAssertEqual(restored.algorithmVersion, 7)
        XCTAssertEqual(restored.reuse?.depthMaps, 14)
        XCTAssertEqual(restored.reuse?.alignment, "reused")
        XCTAssertEqual(restored.cameras.first?.focalPixels, 1360.25)
        XCTAssertEqual(restored.cameras.first?.source, "visual registration")
        XCTAssertEqual(restored.gpuOperations, ["Matching", "Depth"])
        XCTAssertEqual(restored.gpuDevices, ["Apple GPU"])
        XCTAssertEqual(restored.gpuMilliseconds, 125.5)
        XCTAssertEqual(restored.depthExecutions?.first?.acceleratedSearches, 9000)
        XCTAssertEqual(restored.depthExecutions?.first?.actualBackend, "metal")
    }
}
