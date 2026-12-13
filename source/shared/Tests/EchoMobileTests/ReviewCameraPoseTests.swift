import EchoMobile
import Foundation
import XCTest

final class ReviewCameraPoseTests: XCTestCase {
    func testCameraAxesAndCalibratedFrustumMatchReconstructionConvention() throws {
        let camera = try JSONDecoder().decode(
            DesktopCamera.self,
            from: Data(
                """
                {"imageId":"a","centre":[10,20,30],"rotation":[0,0,1,0,1,0,-1,0,0],"focalPixels":1000}
                """.utf8))
        let statistics = try JSONDecoder().decode(
            QualityPhotoStatistics.self,
            from: Data(
                """
                {"id":"a","name":"a.jpg","camera":"test","width":2000,"height":1000,"registered":true,"observations":2,"calibrationSource":"test"}
                """.utf8))
        let pose = ReviewCameraPose(camera: camera, statistics: statistics)
        XCTAssertEqual(pose.forward, SIMD3(1, 0, 0))
        XCTAssertEqual(pose.right, SIMD3(0, 0, -1))
        XCTAssertEqual(pose.halfWidth, 1)
        XCTAssertEqual(pose.halfHeight, 0.5)
        XCTAssertEqual(pose.corners(distance: 4)[0], SIMD3(14, 18, 34))
        XCTAssertEqual(pose.corners(distance: 4)[2], SIMD3(14, 22, 26))
    }
}
