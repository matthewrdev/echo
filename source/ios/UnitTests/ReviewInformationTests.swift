import XCTest

@testable import EchoMobileApp

@MainActor
final class ReviewInformationTests: XCTestCase {
    func testCorrectsOnlyLegacyScaleNoteOnGeoreferencedRuns() {
        let legacy =
            "Phone preview: reduced images, estimated calibration, arbitrary scale. Use desktop processing for final results."
        XCTAssertFalse(ReviewInformationView.processingNote(legacy, georeferenced: true).contains("arbitrary scale"))
        XCTAssertEqual(ReviewInformationView.processingNote(legacy, georeferenced: false), legacy)
        let accuracy = "Absolute elevation datum is unknown."
        XCTAssertEqual(ReviewInformationView.processingNote(accuracy, georeferenced: true), accuracy)
    }
}
