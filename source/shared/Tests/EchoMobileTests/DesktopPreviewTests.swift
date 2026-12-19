import XCTest

@testable import EchoMobile

final class DesktopPreviewTests: XCTestCase {
    func testBindsPreviewToRunningProjectAndBoundsSamples() throws {
        var preview = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"paired","projectName":"","runId":"active","frame":"model-local",
                "status":"running","completedStages":["alignment"],"georeferenced":false,"cameras":[],
                "points":[[1,2,3]],"photos":[],"modelBytes":0}
                """.utf8))
        try preview.validatePreview(project: "paired", run: "active")
        XCTAssertThrowsError(try preview.validatePreview(project: "different", run: "active"))
        XCTAssertThrowsError(try preview.validatePreview(project: "paired", run: "stale"))
        preview.points = Array(repeating: [1, 2, 3], count: 4097)
        XCTAssertThrowsError(try preview.validatePreview(project: "paired", run: "active"))
        preview.points = []
        preview.completedStages = []
        try preview.validatePreview(project: "paired", run: "active")
        preview.status = "completed"
        XCTAssertThrowsError(try preview.validatePreview(project: "paired", run: "active"))
    }
}
