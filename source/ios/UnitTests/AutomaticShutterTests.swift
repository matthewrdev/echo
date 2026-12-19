import XCTest

@testable import EchoMobileApp

final class AutomaticShutterTests: XCTestCase {
    func testRejectsClippedAndFlatPreviews() {
        for value: UInt8 in [0, 128, 255] {
            XCTAssertFalse(AutomaticShutter.suitable(Array(repeating: value, count: 256), width: 16, height: 16))
        }
        XCTAssertTrue(
            AutomaticShutter.suitable((0..<256).map { $0.isMultiple(of: 2) ? 40 : 200 }, width: 16, height: 16))
    }

    func testRequiresFreshStableOverlapWithNewViewpoint() {
        var gate = AutomaticShutter()
        let pair = CaptureGuidanceCorrespondence(reference: .init(x: 0.2, y: 0.4), current: .init(x: 0.26, y: 0.4))
        var frame = CaptureGuidanceResult(
            previewSuitable: true, previewTime: 1, state: "overlap", prompt: "", featureCount: 80, matchCount: 20,
            points: [], correspondences: Array(repeating: pair, count: 12))
        XCTAssertFalse(gate.shouldCapture(frame, template: .general, now: 1))
        XCTAssertFalse(gate.shouldCapture(frame, template: .object, now: 1.1))
        frame.previewTime = 1.4
        XCTAssertTrue(gate.shouldCapture(frame, template: .object, now: 1.5))
        XCTAssertFalse(gate.shouldCapture(frame, template: .object, now: 2.6))
        frame.previewSuitable = false
        frame.previewTime = 3
        XCTAssertFalse(gate.shouldCapture(frame, template: .object, now: 3))
    }
}
