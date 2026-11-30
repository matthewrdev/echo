import AppKit
import EchoRendering

enum TextureAtlasCoverageRaster {
    static func render(
        surface: Surface, artifact: TextureArtifact, image: NSImage, gutter: Int, metricScale: Bool
    ) throws -> TextureAtlasCoverage {
        let size = artifact.size
        guard size > 0, size <= 16_384, artifact.uvs.count == surface.vertices.count else {
            throw CLIError(message: "Atlas dimensions or UV coordinates are invalid.")
        }
        let mask = try coverage(surface: surface, uvs: artifact.uvs, size: size)
        let radius = max(0, min(64, gutter))
        let padded = try dilate(mask, size: size, radius: radius)
        guard let original = image.cgImage(forProposedRect: nil, context: nil, hints: nil),
            let canvas = CGContext(
                data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size * 4,
                space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue),
            let bytes = canvas.data?.assumingMemoryBound(to: UInt8.self)
        else { throw CLIError(message: "Could not allocate atlas coverage preview.") }
        canvas.draw(original, in: CGRect(x: 0, y: 0, width: size, height: size))
        var covered = 0
        var padding = 0
        for index in mask.indices {
            if index % 65536 == 0 { try Task.checkCancellation() }
            if mask[index] != 0 {
                covered += 1
                continue
            }
            let isPadding = padded[index] != 0
            if isPadding { padding += 1 }
            let offset = index * 4
            bytes[offset] = UInt8((Int(bytes[offset]) + (isPadding ? 0 : 180)) / 2)
            bytes[offset + 1] = UInt8((Int(bytes[offset + 1]) + (isPadding ? 180 : 0)) / 2)
            bytes[offset + 2] = UInt8((Int(bytes[offset + 2]) + 220) / 2)
        }
        guard let output = canvas.makeImage() else { throw CLIError(message: "Could not render atlas coverage.") }
        return TextureAtlasCoverage(
            image: NSImage(cgImage: output, size: NSSize(width: size, height: size)),
            statistics: TextureAtlasStatistics(
                size: size, coveredTexels: covered, paddingTexels: padding, gutterPixels: radius,
                chartCount: artifact.chartCount, texelsPerWorldUnit: artifact.texelsPerWorldUnit,
                reusedIslandCount: artifact.reusedIslandCount, sharedSwatchCount: artifact.sharedSwatchCount,
                metricScale: metricScale))
    }

    private static func coverage(surface: Surface, uvs: [[Double]], size: Int) throws -> [UInt8] {
        var mask = [UInt8](repeating: 0, count: size * size)
        for (index, face) in surface.faces.enumerated() {
            if index % 1024 == 0 { try Task.checkCancellation() }
            guard face.count == 3, face.allSatisfy({ $0 >= 0 && $0 < uvs.count }) else {
                throw CLIError(message: "Atlas contains an invalid triangle.")
            }
            let points = face.map { uvs[$0] }
            guard points.allSatisfy({ $0.count >= 2 && $0[0].isFinite && $0[1].isFinite }) else {
                throw CLIError(message: "Atlas contains invalid UV coordinates.")
            }
            let a = CGPoint(x: points[0][0] * Double(size), y: points[0][1] * Double(size))
            let b = CGPoint(x: points[1][0] * Double(size), y: points[1][1] * Double(size))
            let c = CGPoint(x: points[2][0] * Double(size), y: points[2][1] * Double(size))
            fillTriangle(a, b, c, size: size, mask: &mask)
        }
        return mask
    }

    private static func fillTriangle(
        _ a: CGPoint, _ b: CGPoint, _ c: CGPoint, size: Int, mask: inout [UInt8]
    ) {
        let determinant = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y)
        guard abs(determinant) > 1e-12 else { return }
        let left = Int(max(0, min(Double(size), ceil(min(a.x, b.x, c.x) - 0.5))))
        let right = Int(max(-1, min(Double(size - 1), floor(max(a.x, b.x, c.x) - 0.5))))
        let top = Int(max(0, min(Double(size), ceil(min(a.y, b.y, c.y) - 0.5))))
        let bottom = Int(max(-1, min(Double(size - 1), floor(max(a.y, b.y, c.y) - 0.5))))
        guard left <= right, top <= bottom else { return }
        let stepA = (b.y - c.y) / determinant
        let stepB = (c.y - a.y) / determinant
        // UVs and decoded image rows both start at the top. Rasterize pixel
        // centres directly: Quartz paths use a bottom-left origin and a different
        // edge-coverage rule, which flips the mask and inflates tiny triangles.
        for y in top...bottom {
            let py = Double(y) + 0.5 - c.y
            let px = Double(left) + 0.5 - c.x
            var wa = ((b.y - c.y) * px + (c.x - b.x) * py) / determinant
            var wb = ((c.y - a.y) * px + (a.x - c.x) * py) / determinant
            for x in left...right {
                if wa >= -1e-9, wb >= -1e-9, wa + wb <= 1 + 1e-9 { mask[y * size + x] = 1 }
                wa += stepA
                wb += stepB
            }
        }
    }

    private static func dilate(_ mask: [UInt8], size: Int, radius: Int) throws -> [UInt8] {
        if radius == 0 { return mask }
        var horizontal = [UInt8](repeating: 0, count: mask.count)
        for y in 0..<size {
            try Task.checkCancellation()
            let row = y * size
            var count = (0...min(radius, size - 1)).reduce(0) { $0 + (mask[row + $1] == 0 ? 0 : 1) }
            for x in 0..<size {
                horizontal[row + x] = count > 0 ? 1 : 0
                if x >= radius, mask[row + x - radius] != 0 { count -= 1 }
                if x + radius + 1 < size, mask[row + x + radius + 1] != 0 { count += 1 }
            }
        }
        var padded = [UInt8](repeating: 0, count: mask.count)
        var counts = [Int](repeating: 0, count: size)
        for y in 0...min(radius, size - 1) {
            for x in 0..<size { counts[x] += Int(horizontal[y * size + x]) }
        }
        for y in 0..<size {
            try Task.checkCancellation()
            for x in 0..<size {
                padded[y * size + x] = counts[x] > 0 ? 1 : 0
                if y >= radius { counts[x] -= Int(horizontal[(y - radius) * size + x]) }
                if y + radius + 1 < size { counts[x] += Int(horizontal[(y + radius + 1) * size + x]) }
            }
        }
        return padded
    }
}
