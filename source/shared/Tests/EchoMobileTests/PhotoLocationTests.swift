import AppKit
import EchoMobile
import ImageIO
import XCTest

final class PhotoLocationTests: XCTestCase {
    func testLocationRoundTripPreservesImageAndExistingMetadata() throws {
        let bitmap = try XCTUnwrap(
            NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: 32, pixelsHigh: 24, bitsPerSample: 8,
                samplesPerPixel: 3, hasAlpha: false, isPlanar: false, colorSpaceName: .deviceRGB,
                bytesPerRow: 96, bitsPerPixel: 24))
        bitmap.bitmapData?.initialize(repeating: 180, count: bitmap.bytesPerRow * bitmap.pixelsHigh)
        let original = try XCTUnwrap(bitmap.representation(using: .jpeg, properties: [:]))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(original as CFData, nil))
        let annotated = NSMutableData()
        let destination = try XCTUnwrap(CGImageDestinationCreateWithData(annotated, "public.jpeg" as CFString, 1, nil))
        CGImageDestinationAddImageFromSource(
            destination, source, 0,
            [
                kCGImagePropertyOrientation: 6,
                kCGImagePropertyExifDictionary: [kCGImagePropertyExifFocalLength: 4.2],
            ] as CFDictionary)
        XCTAssertTrue(CGImageDestinationFinalize(destination))
        let before = annotated as Data
        let location = PhotoLocation(
            latitude: -33.86, longitude: 151.2, accuracy: 7.5, heading: 123, pitch: -24.5, roll: 12.5, altitude: -4.25)
        let after = try location.adding(to: before)
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID()).jpg")
        defer { try? FileManager.default.removeItem(at: url) }
        try after.write(to: url)
        let decoded = try XCTUnwrap(PhotoLocation.read(url))
        XCTAssertEqual(decoded.latitude, location.latitude, accuracy: 0.00001)
        XCTAssertEqual(decoded.longitude, location.longitude, accuracy: 0.00001)
        XCTAssertEqual(try XCTUnwrap(decoded.accuracy), 8, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(decoded.heading), 123, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(decoded.pitch), -24.5, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(decoded.roll), 12.5, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(decoded.altitude), -4, accuracy: 0.001)
        let afterSource = try XCTUnwrap(CGImageSourceCreateWithData(after as CFData, nil))
        let beforeSource = try XCTUnwrap(CGImageSourceCreateWithData(before as CFData, nil))
        let properties = try XCTUnwrap(CGImageSourceCopyPropertiesAtIndex(afterSource, 0, nil) as? [String: Any])
        XCTAssertEqual(properties[kCGImagePropertyOrientation as String] as? Int, 6)
        let exif = try XCTUnwrap(properties[kCGImagePropertyExifDictionary as String] as? [String: Any])
        XCTAssertEqual(exif[kCGImagePropertyExifFocalLength as String] as? Double, 4.2)
        let beforePixels = try XCTUnwrap(CGImageSourceCreateImageAtIndex(beforeSource, 0, nil)?.dataProvider?.data)
        let afterPixels = try XCTUnwrap(CGImageSourceCreateImageAtIndex(afterSource, 0, nil)?.dataProvider?.data)
        XCTAssertEqual(beforePixels as Data, afterPixels as Data)
        try original.write(to: url)
        XCTAssertNil(PhotoLocation.read(url))
    }

    func testDJIMetadataAndTiltFromRealCaptureWhenAvailable() throws {
        guard let root = ProcessInfo.processInfo.environment["ECHO_REFERENCE_ASSETS_ROOT"] else {
            throw XCTSkip("Set ECHO_REFERENCE_ASSETS_ROOT to run the real DJI metadata check")
        }
        let url = URL(fileURLWithPath: root).appendingPathComponent(
            "blue-lake/northern-buttress/photos/DJI_20241208132209_0154_D.JPG")
        let location = try XCTUnwrap(PhotoLocation.read(url))
        XCTAssertEqual(try XCTUnwrap(location.heading), 349.2, accuracy: 0.01)
        XCTAssertNotNil(location.pitch)
        XCTAssertNotNil(location.roll)
        XCTAssertEqual(PhotoMapFrustum().corners(location: location, distance: 20).count, 4)
        let entries = try ImageMetadataReader().read(url)
        XCTAssertTrue(entries.contains { $0.key.contains("GimbalPitchDegree") })
        XCTAssertTrue(entries.contains { $0.key.contains("FocalLength") })
        XCTAssertTrue(entries.contains { $0.key.contains("GPS") })
    }
}
