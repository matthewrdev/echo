import XCTest

@testable import EchoDesktop

final class ReconstructionPreflightTests: XCTestCase {
    func testDepthEstimateUsesScaledAspectAndOnlyActiveOriginals() {
        var data = project()
        data.images[1].enabled = false
        data.images[2].discarded = true
        let plan = ReconstructionPreflight(project: data, memory: 64 << 30, available: 128)
        XCTAssertEqual(plan.depthBytes, 2048 * 1024 * 8)
        XCTAssertEqual(plan.photos.count, 1)
        XCTAssertEqual(plan.recommendation, .fast)
        XCTAssertTrue(plan.warnings.contains { $0.contains("free space") })
    }

    func testOnlyMatchingInputsAndSettingsCanPredictTime() {
        var data = project()
        let plan = ReconstructionPreflight(project: data, memory: 64 << 30, available: nil)
        XCTAssertTrue(plan.comparable(data))
        XCTAssertEqual(plan.recommendation, .balanced)
        data.settings.depthWidth += 1
        XCTAssertFalse(plan.comparable(data))
        data.settings.depthWidth -= 1
        data.images[1].sourceHash = "changed"
        XCTAssertFalse(plan.comparable(data))
    }

    func testTimingRejectsIncompleteTargetsAndUsesMedian() throws {
        let plan = ReconstructionPreflight(project: project(), memory: 64 << 30, available: nil)
        var forecast = ProcessingForecast(available: nil, preflight: plan)
        forecast.include(try PerformanceTraceFixture.document(id: "a", run: "r", second: 0, duration: 10))
        XCTAssertNil(forecast.milliseconds)
        forecast.durations = [300, 500, 100, 10000]
        XCTAssertEqual(forecast.milliseconds, 400)
    }

    func testArchiveKeepsRequiredDependenciesAndOmitsOtherStages() {
        let files = ["mesh", "export", "matching"].map {
            StoredArtifact(
                path: $0, stage: $0, bytes: 100, fileCount: 1, runs: ["saved"],
                dependencies: $0 == "export" ? ["mesh"] : nil)
        }
        var selection = ProjectCloneSelection(artifacts: files)
        selection.selected = selection.exports
        XCTAssertEqual(selection.included, ["export", "mesh"])
        XCTAssertEqual(selection.bytes, 200)
    }

    func testFailureAdviceRecognisesResourceAndAlignmentProblems() {
        XCTAssertTrue(ProcessingFailureAdvice.action(for: "No space left")?.contains("disk") == true)
        XCTAssertTrue(ProcessingFailureAdvice.action(for: "Camera alignment failed")?.contains("overlapping") == true)
        XCTAssertNil(ProcessingFailureAdvice.action(for: "Unknown failure"))
    }

    private func project() -> ProjectData {
        let photos = (1...3).map { index in
            Photo(
                id: String(index), name: "test", source: "test", preview: "test", width: 4096, height: 2048,
                capturedAt: nil, camera: "Fixture", focalPixels: 3200, enabled: true, sets: [], gps: nil,
                attitude: nil, metadata: [:])
        }
        var settings = ProcessingSettings()
        settings.depthWidth = 2048
        return ProjectData(id: "project", name: "project", revision: 1, images: photos, settings: settings, hints: [])
    }
}
