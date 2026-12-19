import AppKit
import Metal
import XCTest

@testable import EchoRendering

final class SplatRendererTests: XCTestCase {
    private func sample(z: Float = 0, scale: Float = 1) -> Data {
        var data = [Float(0), 0, z, scale, 0.25, 0.125].withUnsafeBytes { Data($0) }
        data.append(contentsOf: [255, 64, 32, 255, 255, 128, 128, 128])
        return data
    }

    func testRejectsCorruptClouds() {
        XCTAssertThrowsError(try SplatCloud(data: Data()))
        XCTAssertThrowsError(try SplatCloud(data: sample().dropLast()))
        XCTAssertThrowsError(try SplatCloud(data: sample(z: .nan)))
        XCTAssertThrowsError(try SplatCloud(data: sample(scale: -1)))
    }

    func testOrderReversesWithCamera() throws {
        let cloud = try SplatCloud(data: sample(z: 2) + sample(z: -2) + sample(z: 1))
        XCTAssertEqual(cloud.order(back: SIMD3(0, 0, 1)), [1, 2, 0])
        XCTAssertEqual(cloud.order(back: SIMD3(0, 0, -1)), [0, 2, 1])
    }

    func testMetalProjectsAnisotropicGaussian() throws {
        guard MTLCreateSystemDefaultDevice() != nil else { throw XCTSkip("Metal unavailable") }
        let renderer = try SplatRenderer(cloud: SplatCloud(data: sample()))
        let image = try XCTUnwrap(NSBitmapImageRep(data: renderer.png(camera: SplatCamera(), size: 128)))
        func red(_ x: Int, _ y: Int) throws -> CGFloat {
            try XCTUnwrap(image.colorAt(x: x, y: y)?.usingColorSpace(.deviceRGB)).redComponent
        }
        XCTAssertGreaterThan(try red(64, 64), try red(80, 64))
        XCTAssertGreaterThan(try red(80, 64), try red(64, 80) + 0.2)
        XCTAssertGreaterThan(try red(64, 64), 0.9)
    }
}
