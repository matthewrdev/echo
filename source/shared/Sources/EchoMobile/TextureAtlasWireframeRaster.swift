import CoreGraphics
import Foundation

public enum TextureAtlasWireframeRaster {
    public static func render(paths: [CGPath], visible: CGRect, pixelsPerUnit: CGFloat) -> CGImage? {
        guard !visible.isEmpty, pixelsPerUnit.isFinite, pixelsPerUnit > 0,
            visible.minX.isFinite, visible.minY.isFinite, visible.maxX.isFinite, visible.maxY.isFinite
        else { return nil }
        // Bound the backing image, not the geometry: every intersecting edge is
        // rasterized again at the current zoom, including subpixel triangles.
        let resolution = min(pixelsPerUnit, 4096 / max(visible.width, visible.height))
        let width = max(1, Int(ceil(visible.width * resolution)))
        let height = max(1, Int(ceil(visible.height * resolution)))
        var mask = [UInt8](repeating: 0, count: width * height)
        for path in paths where path.boundingBoxOfPath.intersects(visible) {
            var start = CGPoint.zero
            var previous = CGPoint.zero
            path.applyWithBlock { element in
                switch element.pointee.type {
                case .moveToPoint:
                    start = element.pointee.points[0]
                    previous = start
                case .addLineToPoint:
                    let next = element.pointee.points[0]
                    line(
                        previous, next, visible: visible, resolution: resolution, width: width, height: height,
                        mask: &mask)
                    previous = next
                case .closeSubpath:
                    line(
                        previous, start, visible: visible, resolution: resolution, width: width, height: height,
                        mask: &mask)
                    previous = start
                default:
                    break
                }
            }
        }
        var pixels = [UInt8](repeating: 0, count: width * height * 4)
        for y in 0..<height {
            for x in 0..<width where mask[y * width + x] != 0 {
                for adjacentY in max(0, y - 1)...min(height - 1, y + 1) {
                    for adjacentX in max(0, x - 1)...min(width - 1, x + 1) {
                        pixels[(adjacentY * width + adjacentX) * 4 + 3] = 204
                    }
                }
            }
        }
        for index in mask.indices where mask[index] != 0 {
            pixels[index * 4 + 1] = 255
            pixels[index * 4 + 2] = 255
            pixels[index * 4 + 3] = 255
        }
        guard let provider = CGDataProvider(data: Data(pixels) as CFData) else { return nil }
        return CGImage(
            width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
            space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }

    private static func line(
        _ a: CGPoint, _ b: CGPoint, visible: CGRect, resolution: CGFloat, width: Int, height: Int, mask: inout [UInt8]
    ) {
        let dx = b.x - a.x
        let dy = b.y - a.y
        var near: CGFloat = 0
        var far: CGFloat = 1
        guard clip(a.x, dx, visible.minX, visible.maxX, near: &near, far: &far),
            clip(a.y, dy, visible.minY, visible.maxY, near: &near, far: &far)
        else { return }
        var x = min(width - 1, max(0, Int(((a.x + near * dx - visible.minX) * resolution).rounded())))
        var y = min(height - 1, max(0, Int(((a.y + near * dy - visible.minY) * resolution).rounded())))
        let endX = min(width - 1, max(0, Int(((a.x + far * dx - visible.minX) * resolution).rounded())))
        let endY = min(height - 1, max(0, Int(((a.y + far * dy - visible.minY) * resolution).rounded())))
        let deltaX = abs(endX - x)
        let deltaY = -abs(endY - y)
        let stepX = x < endX ? 1 : -1
        let stepY = y < endY ? 1 : -1
        var error = deltaX + deltaY
        while true {
            mask[y * width + x] = 1
            if x == endX && y == endY { break }
            let doubled = error * 2
            if doubled >= deltaY {
                error += deltaY
                x += stepX
            }
            if doubled <= deltaX {
                error += deltaX
                y += stepY
            }
        }
    }

    private static func clip(
        _ origin: CGFloat, _ delta: CGFloat, _ minimum: CGFloat, _ maximum: CGFloat,
        near: inout CGFloat, far: inout CGFloat
    ) -> Bool {
        if delta == 0 { return origin >= minimum && origin <= maximum }
        let a = (minimum - origin) / delta
        let b = (maximum - origin) / delta
        near = max(near, min(a, b))
        far = min(far, max(a, b))
        return near <= far
    }
}
