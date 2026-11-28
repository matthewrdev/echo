import EchoMobile
import XCTest

final class ReconstructionTraceTests: XCTestCase {
    func testDesktopTraceContractPersistsWithRunAndSurvivesIntermediateCleanup() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileReviewLibrary(root: root, files: .default)
        let review = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                #"{"version":1,"projectId":"project","projectName":"Cliff","runId":"run","frame":"local","georeferenced":false,"cameras":[],"points":[],"photos":[],"modelBytes":0}"#
                    .utf8))
        let saved = try library.save(review)
        XCTAssertNil(try library.performanceTrace(saved))
        let bytes = Data(
            #"{"schemaVersion":1,"summary":{"id":"attempt","runId":"run","target":"model","status":"completed","durationMilliseconds":2500,"droppedSpans":0},"spans":[{"id":1,"stage":"features","name":"features","kind":"stage","backend":"cpu","status":"completed","startMilliseconds":10,"durationMilliseconds":2400}],"statistics":[{"stage":"features","name":"Feature detection","kind":"compute","backend":"metal","count":5,"totalMilliseconds":2100,"maximumMilliseconds":500,"busyMilliseconds":1900,"gpuMilliseconds":1200}]}"#
                .utf8)
        try bytes.write(to: saved.performanceTraceURL)
        try library.rename(saved, to: "North face")
        try library.removeIntermediates(saved)
        let reopened = FileReviewLibrary(root: root, files: .default)
        let trace = try XCTUnwrap(reopened.performanceTrace(saved))
        XCTAssertEqual(trace.stages.map(\.stage), ["features"])
        XCTAssertEqual(trace.stages.first?.durationMilliseconds, 2400)
        XCTAssertEqual(trace.summary.durationMilliseconds, 2500)
        XCTAssertEqual(trace.gpuMilliseconds, 1200)
        XCTAssertEqual(try Data(contentsOf: saved.performanceTraceURL), bytes)
        XCTAssertThrowsError(try trace.validate(runID: "other"))
        let invalid = Data(
            String(decoding: bytes, as: UTF8.self).replacingOccurrences(
                of: "\"schemaVersion\":1", with: "\"schemaVersion\":2"
            ).utf8)
        try invalid.write(to: saved.performanceTraceURL)
        XCTAssertThrowsError(try reopened.performanceTrace(saved))
        try library.remove(saved)
        XCTAssertFalse(FileManager.default.fileExists(atPath: saved.performanceTraceURL.path))
    }
}
