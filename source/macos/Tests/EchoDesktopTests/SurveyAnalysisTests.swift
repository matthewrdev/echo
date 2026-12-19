import SceneKit
import XCTest

@testable import EchoDesktop
@testable import EchoRendering

final class SurveyAnalysisTests: XCTestCase {
    func testSolarDirectionAndHorizon() throws {
        let origin = GeoPosition(latitude: 0, longitude: 0)
        let noon = try XCTUnwrap(ISO8601DateFormatter().date(from: "2026-03-20T12:00:00Z"))
        XCTAssertGreaterThan(SunDirection.vector(at: noon, origin: origin).y, 0.99)
        XCTAssertLessThan(SunDirection.vector(at: noon.addingTimeInterval(43200), origin: origin).y, -0.99)
        XCTAssertGreaterThan(SunDirection.vector(at: noon.addingTimeInterval(-21600), origin: origin).x, 0.99)
    }

    func testShadowsAndTolerance() throws {
        let roof = SurveyTriangle(a: SIMD3(0, 1, 0), b: SIMD3(0, 1, 3), c: SIMD3(3, 1, 0))
        var faces = (0..<20).map { i in
            let offset = SIMD3(Double(i) * 4, 0, 0)
            return SurveyTriangle(a: roof.a + offset, b: roof.b + offset, c: roof.c + offset)
        }
        let tree = try SurveyTree(&faces, range: faces.indices)
        XCTAssertTrue(tree.blocked(SIMD3(1, 0, 1), sun: SIMD3(0, 1, 0), faces: faces))
        XCTAssertFalse(tree.blocked(SIMD3(2, 0, 2), sun: SIMD3(0, 1, 0), faces: faces))
        XCTAssertFalse(tree.blocked(roof.centre, sun: SIMD3(0, 1, 0), faces: faces))
        XCTAssertTrue(tree.within(1.01, of: SIMD3(1, 0, 1), faces: faces))
        XCTAssertFalse(tree.within(0.99, of: SIMD3(1, 0, 1), faces: faces))
        XCTAssertEqual(roof.distanceSquared(to: SIMD3(2, 1, 2)), 0.5, accuracy: 1e-8)
    }

}
