import AppKit
import ImageIO

final class ArtifactImageRenderer {
    func depth(_ map: DepthMap, confidence: Bool) throws -> NSImage {
        let dimensions = map.width.multipliedReportingOverflow(by: map.height)
        let validDimensions = map.width > 0 && map.height > 0 && !dimensions.overflow
        guard validDimensions, dimensions.partialValue <= Int.max / 4,
            map.depth.count == dimensions.partialValue, map.confidence.count == map.depth.count
        else {
            throw CLIError(message: "Depth image dimensions do not match its samples.")
        }
        var near = Float.infinity
        var far = -Float.infinity
        for depth in map.depth where depth.isFinite && depth > 0 {
            near = min(near, depth)
            far = max(far, depth)
        }
        let range = max(0.001, far - near)
        var bytes = [UInt8](repeating: 0, count: map.depth.count * 4)
        for index in map.depth.indices {
            if index % 65536 == 0 { try Task.checkCancellation() }
            let depth = map.depth[index]
            guard depth.isFinite && depth > 0 else { continue }
            let value = confidence ? map.confidence[index] : (depth - near) / range
            let hue = (1 - min(1, max(0, value.isFinite ? value : 0))) * 3.9
            // HSV with fixed saturation/brightness, without per-pixel NSColor allocations.
            let chroma: Float = 0.95 * 0.8
            let secondary = chroma * (1 - abs(hue.truncatingRemainder(dividingBy: 2) - 1))
            let base: Float = 0.95 - chroma
            let red = hue < 1 ? chroma : hue < 2 ? secondary : 0
            let green = hue < 1 ? secondary : hue < 3 ? chroma : secondary
            let blue = hue < 2 ? 0 : hue < 3 ? secondary : chroma
            bytes[index * 4] = UInt8((red + base) * 255)
            bytes[index * 4 + 1] = UInt8((green + base) * 255)
            bytes[index * 4 + 2] = UInt8((blue + base) * 255)
            bytes[index * 4 + 3] = 255
        }
        let data = Data(bytes)
        guard let provider = CGDataProvider(data: data as CFData),
            let image = CGImage(
                width: map.width, height: map.height, bitsPerComponent: 8, bitsPerPixel: 32,
                bytesPerRow: map.width * 4, space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
        else {
            throw CLIError(message: "Could not render depth image.")
        }
        return NSImage(cgImage: image, size: NSSize(width: map.width, height: map.height))
    }

    /// Colours semantic labels at the depth map's resolution so the semantic and depth modes
    /// share one canvas: vegetation green, rock brown, sky blue, mixed amber, unknown grey.
    func semantics(_ map: SemanticProbabilityMap, width: Int, height: Int) throws -> NSImage {
        let dimensions = width.multipliedReportingOverflow(by: height)
        guard map.isValid, width > 0, height > 0, !dimensions.overflow, dimensions.partialValue <= Int.max / 4
        else {
            throw CLIError(message: "Semantic image dimensions do not match its samples.")
        }
        var bytes = [UInt8](repeating: 0, count: dimensions.partialValue * 4)
        for y in 0..<height {
            if y % 256 == 0 { try Task.checkCancellation() }
            let v = (Double(y) + 0.5) / Double(height)
            for x in 0..<width {
                guard let sample = map.sample(u: (Double(x) + 0.5) / Double(width), v: v) else { continue }
                let colour: (UInt8, UInt8, UInt8)
                switch sample.label {
                case .vegetation: colour = (40, 200, 60)
                case .rock: colour = (170, 120, 80)
                case .sky: colour = (80, 150, 230)
                case .mixed: colour = (230, 180, 40)
                case .unknown: colour = (110, 110, 110)
                }
                let index = (y * width + x) * 4
                bytes[index] = colour.0
                bytes[index + 1] = colour.1
                bytes[index + 2] = colour.2
                bytes[index + 3] = 255
            }
        }
        guard let provider = CGDataProvider(data: Data(bytes) as CFData),
            let image = CGImage(
                width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
                bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
        else {
            throw CLIError(message: "Could not render semantic image.")
        }
        return NSImage(cgImage: image, size: NSSize(width: width, height: height))
    }

    private func load(_ url: URL) throws -> CGImage {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
            let image = CGImageSourceCreateImageAtIndex(source, 0, nil)
        else {
            throw CLIError(message: "Cannot open image: \(url.lastPathComponent)")
        }
        return image
    }

    private func canvas(width: Int, height: Int) throws -> CGContext {
        guard
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else {
            throw CLIError(message: "Could not allocate image preview.")
        }
        return context
    }

    private func image(_ context: CGContext) throws -> NSImage {
        guard let image = context.makeImage() else { throw CLIError(message: "Could not render artifact.") }
        return NSImage(cgImage: image, size: NSSize(width: context.width, height: context.height))
    }
}
