import XCTest

@testable import EchoMobile

final class VideoFrameSelectionTests: XCTestCase {
    func testSampleCountIsBoundedAcrossVideoDurations() throws {
        XCTAssertThrowsError(try VideoFrameSelection.intervals(duration: .nan))
        XCTAssertThrowsError(try VideoFrameSelection.intervals(duration: 0))
        XCTAssertEqual(try VideoFrameSelection.intervals(duration: 0.1), 3)
        XCTAssertEqual(try VideoFrameSelection.intervals(duration: 9.3), 10)
        XCTAssertEqual(try VideoFrameSelection.intervals(duration: 3000), 180)
    }

    func testSharpestDistinctFrameWinsUnlessClipped() {
        let candidates = [sample(300, 15), sample(120, 255), sample(400, 63, clipping: 0.5), sample(100, 127)]
        XCTAssertEqual(VideoFrameSelection.bestIndex(in: candidates, previous: nil), 0)
        XCTAssertEqual(VideoFrameSelection.bestIndex(in: candidates, previous: 0), 1)
        XCTAssertNil(VideoFrameSelection.bestIndex(in: [sample(50, 63), sample(70, 3)], previous: 0))
    }

    private func sample(_ sharpness: Double, _ fingerprint: UInt64, clipping: Double = 0) -> CaptureQualityResult {
        CaptureQualityResult(
            url: URL(fileURLWithPath: "/video.mov"), sharpness: sharpness,
            darkFraction: 0, brightFraction: clipping, fingerprint: fingerprint)
    }
}
