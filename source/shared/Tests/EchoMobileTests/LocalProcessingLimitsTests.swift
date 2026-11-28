import EchoMobile
import XCTest

final class LocalProcessingLimitsTests: XCTestCase {
    func testPhoneLimitRespectsLowerHardwareLimit() {
        XCTAssertEqual(LocalProcessingLimits.photoLimit(deviceLimit: 250), 200)
        XCTAssertEqual(LocalProcessingLimits.photoLimit(deviceLimit: 40), 40)
        XCTAssertEqual(LocalProcessingLimits.photoLimit(deviceLimit: 0), 0)
    }
}
