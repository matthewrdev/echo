import EchoDiagnostics
import XCTest

final class EchoLoggingTests: XCTestCase {
    func testOperationCorrelatesStartAndCompletionWithDuration() throws {
        let logger = RecordingLogger()
        let operation = EchoLogOperation("test.operation", logger: logger, fields: ["photos": "3"])
        let value = operation.perform { 42 }
        XCTAssertEqual(value, 42)
        let records = logger.records
        XCTAssertEqual(records.map(\.event), ["test.operation.started", "test.operation.completed"])
        XCTAssertEqual(records[0].fields["operationId"], records[1].fields["operationId"])
        XCTAssertEqual(records[1].fields["photos"], "3")
        XCTAssertGreaterThanOrEqual(try XCTUnwrap(Int(records[1].fields["elapsedMs"] ?? "")), 0)
    }

    func testFailurePreservesErrorIdentityWithoutSensitiveUserInfo() {
        let logger = RecordingLogger()
        let error = NSError(
            domain: NSURLErrorDomain, code: NSURLErrorCannotConnectToHost,
            userInfo: [NSLocalizedDescriptionKey: "secret-token", NSURLErrorFailingURLStringErrorKey: "secret-url"])
        let operation = EchoLogOperation("test.request", logger: logger)
        XCTAssertThrowsError(try operation.perform { throw error })
        let record = logger.records.last!
        XCTAssertEqual(record.event, "test.request.failed")
        XCTAssertEqual(record.level, .error)
        XCTAssertEqual(record.fields["errorCode"], String(NSURLErrorCannotConnectToHost))
        XCTAssertFalse(record.fields.values.contains { $0.contains("secret") })
    }

    func testAsyncCancellationIsNotReportedAsAnError() async {
        let logger = RecordingLogger()
        let operation = EchoLogOperation("test.request", logger: logger)
        do {
            try await operation.performAsync {
                await Task.yield()
                throw CancellationError()
            }
            XCTFail("Cancellation must propagate")
        } catch is CancellationError {
        } catch { XCTFail("Unexpected error: \(error)") }
        XCTAssertEqual(logger.records.last?.event, "test.request.cancelled")
        XCTAssertEqual(logger.records.last?.level, .info)
        XCTAssertFalse(logger.records.contains { $0.event.hasSuffix(".completed") })
    }
}
