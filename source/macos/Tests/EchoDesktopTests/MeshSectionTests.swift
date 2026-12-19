import EchoRendering
import SceneKit
import XCTest

@testable import EchoDesktop

final class MeshSectionTests: XCTestCase {
    func testContoursAndVerticalCut() async throws {
        let surface = Surface(vertices: [[0, 0, 0], [2, 0, 0], [0, 3, 0]], faces: [[0, 1, 2]], sourceImages: [])
        let geometry = SurfaceGeometryBuilder().make(surface: surface, uvs: [], texture: nil, mode: .solid)
        let reader = try XCTUnwrap(MeshSectionReader(geometry))
        let lines = try await reader.sections(normal: SIMD3(0, 1, 0), level: 0, interval: 1)
        XCTAssertEqual(lines.map(\.start.y), [1, 2])
        let cut = try await reader.sections(normal: SIMD3(1, 0, 0), level: 1, interval: nil)
        XCTAssertEqual(cut.first?.start, SIMD3(1, 0, 0))
        XCTAssertEqual(cut.first?.end, SIMD3(1, 1.5, 0))
    }

    func testOppositeWindingDistinguishesFloorFromRoof() {
        let floor = SurfaceInclination.colour(normal: SIMD3(0, 1, 0))
        let roof = SurfaceInclination.colour(normal: SIMD3(0, -1, 0))
        XCTAssertNotEqual(floor, roof)
        XCTAssertEqual(SurfaceInclination.colour(normal: .zero), SIMD3(repeating: 0.45))
    }
}
