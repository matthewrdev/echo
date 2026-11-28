import EchoMobile
import XCTest

final class RearCameraHeadingTests: XCTestCase {
    func testRearOpticalAxisUsesTrueNorthAndRejectsVerticalViews() throws {
        XCTAssertEqual(try XCTUnwrap(RearCameraHeading.degrees(m31: -1, m32: 0)), 0, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(RearCameraHeading.degrees(m31: 0, m32: 1)), 90, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(RearCameraHeading.degrees(m31: 1, m32: 0)), 180, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(RearCameraHeading.degrees(m31: 0, m32: -0.5)), 270, accuracy: 0.001)
        XCTAssertNil(RearCameraHeading.degrees(m31: 0, m32: 0))
        XCTAssertNil(RearCameraHeading.degrees(m31: .nan, m32: 1))
    }
}
