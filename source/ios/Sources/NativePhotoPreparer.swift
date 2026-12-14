import CryptoKit
import EchoMobile
import Foundation
import ImageIO
import UniformTypeIdentifiers

struct NativePhotoPreparer: Sendable {
    func prepare(
        project: CaptureProject, photos: [URL], directory: URL, target: String, settings: PhoneProcessingSettings,
        polygon: ProcessingPolygon?, checkpoint: @Sendable () async throws -> Void,
        progress: @Sendable (Int, Int) -> Void
    ) async throws
        -> NativeAlignmentRequest
    {
        guard (3...settings.photoLimit).contains(photos.count) else {
            throw MobileError("Choose 3–\(settings.photoLimit) photographs for these processing settings.")
        }
        var inputs: [NativePhotoInput] = []
        for photo in photos {
            try Task.checkCancellation()
            try await checkpoint()
            let input = try autoreleasepool {
                try preparePhoto(photo, directory: directory, dimension: settings.imageDimension)
            }
            inputs.append(input)
            progress(inputs.count, photos.count)
        }
        return NativeAlignmentRequest(
            polygon: polygon, settings: settings, target: target,
            captureId: project.id.uuidString, name: project.name, inputDirectory: directory.path,
            outputPath: directory.appendingPathComponent("review.json").path, photos: inputs)
    }

    private func preparePhoto(_ url: URL, directory: URL, dimension: Int) throws -> NativePhotoInput {
        let data = try Data(contentsOf: url, options: .mappedIfSafe)
        guard data.count <= 40 * 1024 * 1024,
            let source = CGImageSourceCreateWithData(data as CFData, nil),
            let image = CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true,
                    kCGImageSourceCreateThumbnailWithTransform: true,
                    kCGImageSourceThumbnailMaxPixelSize: dimension,
                    kCGImageSourceShouldCacheImmediately: true,
                ] as CFDictionary), image.width >= 32, image.height >= 32
        else { throw MobileError("A photograph could not be prepared: \(url.lastPathComponent)") }
        let id = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        var gray = Data(count: image.width * image.height)
        try gray.withUnsafeMutableBytes { buffer in
            guard
                let context = CGContext(
                    data: buffer.baseAddress, width: image.width, height: image.height, bitsPerComponent: 8,
                    bytesPerRow: image.width, space: CGColorSpaceCreateDeviceGray(),
                    bitmapInfo: CGImageAlphaInfo.none.rawValue)
            else { throw MobileError("Not enough memory to prepare this photograph.") }
            context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        }
        try gray.write(to: directory.appendingPathComponent(id + ".gray"), options: .atomic)
        let thumbnail = directory.appendingPathComponent(id + ".jpg")
        guard
            let destination = CGImageDestinationCreateWithURL(
                thumbnail as CFURL, UTType.jpeg.identifier as CFString, 1, nil)
        else { throw MobileError("Could not save a preview photograph.") }
        CGImageDestinationAddImage(
            destination, image, [kCGImageDestinationLossyCompressionQuality: 0.7] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { throw MobileError("Could not save a preview photograph.") }
        let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
        let exif = properties?[kCGImagePropertyExifDictionary] as? [CFString: Any]
        let focal35 = (exif?[kCGImagePropertyExifFocalLenIn35mmFilm] as? NSNumber)?.doubleValue ?? 0
        let estimate = Double(image.width) * 0.8660254
        let focal = focal35 > 0 ? Double(max(image.width, image.height)) * focal35 / 36 : estimate
        let location = PhotoLocation.read(url)
        let gps = location.flatMap { location in
            abs(location.latitude) <= 85
                ? NativePhotoPosition(
                    latitude: location.latitude, longitude: location.longitude, altitude: location.altitude,
                    uncertaintyMetres: max(1, location.accuracy ?? 10)) : nil
        }
        return NativePhotoInput(
            attitude: location.flatMap(NativePhotoAttitude.init), gps: gps, id: id, name: url.lastPathComponent,
            width: image.width, height: image.height,
            focalPixels: focal.isFinite && focal >= 1 && focal <= 10000 ? focal : estimate)
    }
}
