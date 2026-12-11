import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferPhotoLocationTests: XCTestCase {
    func testReadsSignedGPSFromJPEGMetadata() throws {
        let data = try jpeg(gps: [
            kCGImagePropertyGPSLatitude: 33.86,
            kCGImagePropertyGPSLatitudeRef: "S",
            kCGImagePropertyGPSLongitude: 151.21,
            kCGImagePropertyGPSLongitudeRef: "E",
        ])
        let location = try XCTUnwrap(QuickTransferPhotoLocation.read(data))
        XCTAssertEqual(location.latitude, -33.86, accuracy: 0.0001)
        XCTAssertEqual(location.longitude, 151.21, accuracy: 0.0001)
        XCTAssertEqual(QuickTransferPhotoLocation.read(Data(data.dropLast(2))), location)
    }

    func testMissingAndInvalidGPSStayUnknown() throws {
        XCTAssertNil(QuickTransferPhotoLocation.read(Data([0, 1, 2])))
        XCTAssertNil(QuickTransferPhotoLocation.read(try jpeg(gps: [:])))
        XCTAssertNil(
            QuickTransferPhotoLocation.read(
                try jpeg(gps: [
                    kCGImagePropertyGPSLatitude: 95,
                    kCGImagePropertyGPSLatitudeRef: "N",
                    kCGImagePropertyGPSLongitude: 151.21,
                    kCGImagePropertyGPSLongitudeRef: "E",
                ])))
    }

    private func jpeg(gps: [CFString: Any]) throws -> Data {
        let context = try XCTUnwrap(
            CGContext(
                data: nil, width: 8, height: 8, bitsPerComponent: 8, bytesPerRow: 32,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue))
        let image = try XCTUnwrap(context.makeImage())
        let data = NSMutableData()
        let output = try XCTUnwrap(CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil))
        CGImageDestinationAddImage(output, image, [kCGImagePropertyGPSDictionary: gps] as CFDictionary)
        XCTAssertTrue(CGImageDestinationFinalize(output))
        return data as Data
    }
}
