import EchoMobile
import XCTest
import simd

final class TurntableOrbitTests: XCTestCase {
    func testRepeatedDiagonalDragsKeepHorizonLevelAndPivotFixedInCameraSpace() {
        var transform = matrix_identity_float4x4
        transform.columns.3 = SIMD4(0, 0, 5, 1)
        let pivot = SIMD3<Float>(0.7, 0.3, 0)
        let projectedPivot = simd_inverse(transform) * SIMD4(pivot, 1)
        let distance = simd_distance(SIMD3<Float>(0, 0, 5), pivot)
        for index in 0..<1000 {
            transform = TurntableOrbit.rotate(
                transform: transform, pivot: pivot, delta: SIMD2(13, index % 70 < 35 ? 9 : -9))
            XCTAssertEqual(transform.columns.0.y, 0, accuracy: 0.0001, "Orbit must never introduce roll")
            XCTAssertGreaterThan(transform.columns.1.y, 0, "Camera must not flip upside down")
            let position = SIMD3(transform.columns.3.x, transform.columns.3.y, transform.columns.3.z)
            XCTAssertEqual(simd_distance(position, pivot), distance, accuracy: 0.001)
            let movedPivot = simd_inverse(transform) * SIMD4(pivot, 1)
            XCTAssertLessThan(
                simd_length(movedPivot - projectedPivot), 0.001, "Picked point must stay under the finger")
        }
    }

    func testExtremeVerticalDragsStopBeforePolesAndCanReverse() {
        var transform = matrix_identity_float4x4
        for direction: Float in [1, -1] {
            transform = TurntableOrbit.rotate(
                transform: transform, pivot: .zero, delta: SIMD2(0, direction * 10000))
            let elevation = asin(-transform.columns.2.y)
            XCTAssertEqual(elevation, direction * 1.55, accuracy: 0.0001)
            XCTAssertGreaterThan(transform.columns.1.y, 0)
        }
        transform = TurntableOrbit.rotate(transform: transform, pivot: .zero, delta: SIMD2(0, 20))
        XCTAssertGreaterThan(asin(-transform.columns.2.y), -1.55)
    }
}
