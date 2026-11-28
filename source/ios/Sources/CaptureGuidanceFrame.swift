import Accelerate
import CoreVideo
import Foundation
import ImageIO

struct CaptureGuidanceFrame {
    let width: Int
    let height: Int
    let pixels: [UInt8]
    let preview: CGImage?

    init?(buffer: CVPixelBuffer) {
        guard CVPixelBufferGetPixelFormatType(buffer) == kCVPixelFormatType_32BGRA else { return nil }
        CVPixelBufferLockBaseAddress(buffer, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(buffer, .readOnly) }
        guard let address = CVPixelBufferGetBaseAddress(buffer) else { return nil }
        let sourceWidth = CVPixelBufferGetWidth(buffer)
        let sourceHeight = CVPixelBufferGetHeight(buffer)
        let scale = min(1, 640.0 / Double(max(sourceWidth, sourceHeight)))
        let width = Int(Double(sourceWidth) * scale)
        let height = Int(Double(sourceHeight) * scale)
        guard width >= 32, height >= 32 else { return nil }
        var source = vImage_Buffer(
            data: address, height: vImagePixelCount(sourceHeight), width: vImagePixelCount(sourceWidth),
            rowBytes: CVPixelBufferGetBytesPerRow(buffer))
        var color = [UInt8](repeating: 0, count: width * height * 4)
        let error = color.withUnsafeMutableBytes { bytes in
            var target = vImage_Buffer(
                data: bytes.baseAddress, height: vImagePixelCount(height), width: vImagePixelCount(width),
                rowBytes: width * 4)
            return vImageScale_ARGB8888(&source, &target, nil, vImage_Flags(kvImageHighQualityResampling))
        }
        guard error == kvImageNoError else { return nil }
        self.init(color: color, width: width, height: height)
    }

    init?(photo: Data) {
        guard let source = CGImageSourceCreateWithData(photo as CFData, nil),
            let image = CGImageSourceCreateThumbnailAtIndex(
                source, 0,
                [
                    kCGImageSourceCreateThumbnailFromImageAlways: true,
                    kCGImageSourceCreateThumbnailWithTransform: true,
                    kCGImageSourceThumbnailMaxPixelSize: 640,
                ] as CFDictionary)
        else { return nil }
        let width = image.width
        let height = image.height
        guard width >= 32, height >= 32 else { return nil }
        var color = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = color.withUnsafeMutableBytes { bytes -> Bool in
            guard
                let context = CGContext(
                    data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8,
                    bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
                    bitmapInfo: CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.premultipliedFirst.rawValue)
            else { return false }
            context.interpolationQuality = .high
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        guard drawn else { return nil }
        self.init(color: color, width: width, height: height)
    }

    private init(color: [UInt8], width: Int, height: Int) {
        self.width = width
        self.height = height
        pixels = stride(from: 0, to: color.count, by: 4).map { offset in
            let blue = 29 * Int(color[offset])
            let green = 150 * Int(color[offset + 1])
            let red = 77 * Int(color[offset + 2])
            return UInt8((blue + green + red) >> 8)
        }
        #if DEBUG
            preview = CGDataProvider(data: Data(color) as CFData).flatMap { provider in
                CGImage(
                    width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
                    space: CGColorSpaceCreateDeviceRGB(),
                    bitmapInfo: CGBitmapInfo(
                        rawValue: CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.premultipliedFirst.rawValue
                    ),
                    provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent)
            }
        #else
            preview = nil
        #endif
    }
}
