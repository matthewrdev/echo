import UIKit
import XCTest

@testable import EchoMobileApp

final class CaptureGuidanceModeTests: XCTestCase {
    func testDefaultsAndSavedModes() throws {
        let suite = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        XCTAssertEqual(CaptureGuidanceMode.load(from: defaults), .ghost)
        defaults.set(false, forKey: "capture-guidance-enabled")
        XCTAssertEqual(CaptureGuidanceMode.load(from: defaults), .off)
        for mode in CaptureGuidanceMode.allCases {
            mode.save(to: defaults)
            XCTAssertEqual(CaptureGuidanceMode.load(from: defaults), mode)
        }
    }

    @MainActor
    func testGhostNeedsOnlyAPhotoAndGuidedNeedsAlignment() {
        let overlay = CaptureGhostOverlay(frame: CGRect(x: 0, y: 0, width: 120, height: 180))
        overlay.mode = .ghost
        XCTAssertTrue(overlay.isHidden)
        let image = UIGraphicsImageRenderer(size: CGSize(width: 40, height: 30)).image { _ in }
        overlay.setReference(image)
        XCTAssertFalse(overlay.isHidden)
        overlay.mode = .guided
        XCTAssertTrue(overlay.isHidden)
        overlay.mode = .ghost
        XCTAssertFalse(overlay.isHidden)
        overlay.mode = .off
        XCTAssertTrue(overlay.isHidden)
    }
}
