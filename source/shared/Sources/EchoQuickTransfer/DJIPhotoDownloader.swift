import Foundation
import ImageIO
import UniformTypeIdentifiers

@MainActor
public final class DJIPhotoDownloader: QuickTransferDownloading {
    public init() {}

    public func location(_ photo: QuickTransferPhoto) async throws -> QuickTransferPhotoLocation? {
        let count = min(photo.byteCount, 262_144)
        guard count > 0 else { return nil }
        let data = try await DJIHTTPDownload(limit: count, range: true).fetch(path: photo.originalPath, prefix: count)
        return QuickTransferPhotoLocation.read(data)
    }

    public func original(_ photo: QuickTransferPhoto) async throws -> Data {
        guard photo.byteCount > 0, photo.byteCount <= 40 * 1024 * 1024 else {
            throw QuickTransferError("\(photo.name) exceeds Echo's 40 MB photo limit.")
        }
        let data = try await DJIHTTPDownload(limit: photo.byteCount, range: false).fetch(
            path: photo.originalPath, prefix: nil)
        guard data.count == photo.byteCount, data.starts(with: [0xff, 0xd8]),
            let image = CGImageSourceCreateWithData(data as CFData, nil),
            CGImageSourceGetStatus(image) == .statusComplete,
            CGImageSourceGetType(image) as String? == UTType.jpeg.identifier
        else {
            throw QuickTransferError(
                "\(photo.name) is incomplete or is not a JPEG. Capture JPEG or JPEG+RAW for this prototype.")
        }
        return data
    }

    public func thumbnail(_ photo: QuickTransferPhoto) async throws -> Data? {
        let count = min(photo.byteCount, 65_536)
        guard count > 0 else { return nil }
        let data = try await DJIHTTPDownload(limit: count, range: true).fetch(path: photo.originalPath, prefix: count)
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let thumbnail = CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageIfAbsent: false,
                    kCGImageSourceThumbnailMaxPixelSize: 240,
                    kCGImageSourceCreateThumbnailWithTransform: true,
                ] as CFDictionary)
        else { return nil }
        let output = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(output, UTType.jpeg.identifier as CFString, 1, nil)
        else {
            return nil
        }
        CGImageDestinationAddImage(destination, thumbnail, nil)
        guard CGImageDestinationFinalize(destination) else { return nil }
        return output as Data
    }
}
