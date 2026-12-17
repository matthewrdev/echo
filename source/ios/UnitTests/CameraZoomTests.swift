import XCTest

@testable import EchoMobileApp

final class CameraZoomTests: XCTestCase {
    func testTripleCameraIncludesTwoTimesCropAndFiveTimesTelephoto() {
        let choices = CameraZoom.presets(hasUltraWide: true, switches: [2, 10], range: 1...20)
        XCTAssertEqual(choices.map(\.magnification), [0.5, 1, 2, 5])
        XCTAssertEqual(choices.map(\.factor), [1, 2, 4, 10])
        XCTAssertEqual(choices[1].fieldOfView(atMinimumZoom: 90), 53.1301, accuracy: 0.001)
    }

    func testDualCameraDoesNotDuplicateOpticalTwoTimes() {
        let choices = CameraZoom.presets(hasUltraWide: false, switches: [2], range: 1...10)
        XCTAssertEqual(choices.map(\.magnification), [1, 2])
    }

    func testSingleCameraHonorsZoomLimit() {
        let choices = CameraZoom.presets(hasUltraWide: false, switches: [], range: 1...1.5)
        XCTAssertEqual(choices.map(\.magnification), [1])
    }
}
