import CoreGraphics
import Foundation
import ImageIO

public enum CaptureQualityAnalyzer {
    public static func analyze(_ urls: [URL]) throws -> [CaptureQualityResult] {
        var results: [CaptureQualityResult] = []
        for url in urls {
            try Task.checkCancellation()
            do {
                var result = try inspect(url)
                result.duplicateOf =
                    results.first {
                        $0.failure == nil && ($0.fingerprint ^ result.fingerprint).nonzeroBitCount <= 4
                    }?.url
                results.append(result)
            } catch is CancellationError { throw CancellationError() } catch {
                results.append(
                    CaptureQualityResult(
                        url: url, sharpness: 0, darkFraction: 0,
                        brightFraction: 0, fingerprint: 0, failure: "Could not read photograph"))
            }
        }
        return results
    }

    private static func inspect(_ url: URL) throws -> CaptureQualityResult {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
            let image = CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true,
                    kCGImageSourceCreateThumbnailWithTransform: true,
                    kCGImageSourceThumbnailMaxPixelSize: 256,
                ] as CFDictionary)
        else { throw MobileError("Cannot decode photo.") }
        return try inspect(image, url: url)
    }

    static func inspect(_ image: CGImage, url: URL) throws -> CaptureQualityResult {
        let width = image.width
        let height = image.height
        guard width > 2, height > 2 else { throw MobileError("Photo is too small.") }
        var pixels = [UInt8](repeating: 0, count: width * height)
        let rendered = pixels.withUnsafeMutableBytes { bytes -> Bool in
            guard
                let context = CGContext(
                    data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8,
                    bytesPerRow: width, space: CGColorSpaceCreateDeviceGray(),
                    bitmapInfo: CGImageAlphaInfo.none.rawValue)
            else { return false }
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        guard rendered else { throw MobileError("Cannot inspect photo.") }
        var sum = 0.0
        var squares = 0.0
        for y in 1..<(height - 1) {
            for x in 1..<(width - 1) {
                let i = y * width + x
                let laplacian = Double(
                    Int(pixels[i - 1]) + Int(pixels[i + 1]) + Int(pixels[i - width]) + Int(pixels[i + width]) - 4
                        * Int(pixels[i]))
                sum += laplacian
                squares += laplacian * laplacian
            }
        }
        let count = Double((width - 2) * (height - 2))
        var fingerprint: UInt64 = 0
        for y in 0..<8 {
            for x in 0..<8 {
                let row = min(height - 1, (y * 2 + 1) * height / 16) * width
                let left = min(width - 1, x * width / 9)
                let right = min(width - 1, (x + 1) * width / 9)
                if pixels[row + left] > pixels[row + right] { fingerprint |= UInt64(1) << (y * 8 + x) }
            }
        }
        return CaptureQualityResult(
            url: url, sharpness: max(0, squares / count - pow(sum / count, 2)),
            darkFraction: Double(pixels.filter { $0 <= 5 }.count) / Double(pixels.count),
            brightFraction: Double(pixels.filter { $0 >= 250 }.count) / Double(pixels.count), fingerprint: fingerprint)
    }
}
