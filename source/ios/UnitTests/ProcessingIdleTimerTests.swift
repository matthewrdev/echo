import EchoDiagnostics
import EchoMobile
import UIKit
import XCTest

@testable import EchoMobileApp

@MainActor
final class ProcessingIdleTimerTests: XCTestCase {
    func testOverlappingTransfersRestoreIdleTimerOnlyAfterLastExit() async {
        let app = UIApplication.shared
        let original = app.isIdleTimerDisabled
        defer { app.isIdleTimerDisabled = original }
        let activity = ForegroundActivity(application: app)
        for previous in [false, true] {
            app.isIdleTimerDisabled = previous
            let first = activity.keepAwake {}
            let second = activity.keepAwake {
                try? await Task.sleep(for: .seconds(60))
            }
            await first.value
            XCTAssertTrue(app.isIdleTimerDisabled)
            second.cancel()
            await second.value
            XCTAssertEqual(app.isIdleTimerDisabled, previous)
        }
    }

    func testIdleTimerRestoredAfterCancellationAndPreparationFailure() async throws {
        let files = FileManager.default
        let root = files.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let app = UIApplication.shared
        let original = app.isIdleTimerDisabled
        defer {
            app.isIdleTimerDisabled = original
            try? files.removeItem(at: root)
        }

        let captures = FileCaptureLibrary(root: root, files: files)
        let project = try captures.create(name: "Idle timer")
        let engine = NativeAlignmentEngine(
            activity: ForegroundActivity(application: app),
            preparer: NativePhotoPreparer(), library: FileReviewLibrary(root: root, files: files),
            captures: captures, jobs: FileProcessingJobStore(captures: captures, files: files),
            logger: ConsoleEchoLogger(subsystem: "EchoMobileUnitTests"))
        let missingPhotos = (1...3).map { root.appendingPathComponent("\($0).jpg") }

        for previousState in [false, true] {
            app.isIdleTimerDisabled = previousState
            engine.start(project: project, photos: [], target: "model")
            XCTAssertEqual(app.isIdleTimerDisabled, previousState)

            engine.start(project: project, photos: missingPhotos, target: "model")
            XCTAssertTrue(engine.working, engine.message)
            XCTAssertTrue(app.isIdleTimerDisabled)
            if !previousState { engine.cancel() }
            for _ in 0..<200 {
                if !engine.working { break }
                try await Task.sleep(for: .milliseconds(10))
            }
            XCTAssertFalse(engine.working)
            XCTAssertEqual(app.isIdleTimerDisabled, previousState)
        }
    }
}
