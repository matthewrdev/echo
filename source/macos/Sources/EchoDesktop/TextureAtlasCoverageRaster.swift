import AppKit
import EchoRendering

enum TextureAtlasCoverageRaster {
    static func render(
        surface: Surface, artifact: TextureArtifact, image: NSImage, gutter: Int, metricScale: Bool
    ) throws -> TextureAtlasCoverage {
        try render(
            surface: surface, artifact: artifact, image: image, width: artifact.size, height: artifact.size,
            gutter: gutter, metricScale: metricScale)
    }

    static func render(
        surface: Surface, artifact: TextureArtifact, image: NSImage, width: Int, height: Int,
        gutter: Int?, metricScale: Bool
    ) throws -> TextureAtlasCoverage {
        let validDimensions = width > 0 && height > 0 && width <= 16_384 && height <= 16_384
        guard validDimensions, artifact.uvs.count == surface.vertices.count else {
            throw CLIError(message: "Atlas dimensions or UV coordinates are invalid.")
        }
        let mask = try coverage(surface: surface, uvs: artifact.uvs, width: width, height: height)
        let radius = max(0, min(64, gutter ?? 0))
        let padded = try dilate(mask, width: width, height: height, radius: radius)
        guard let original = image.cgImage(forProposedRect: nil, context: nil, hints: nil),
            let canvas = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue),
            let bytes = canvas.data?.assumingMemoryBound(to: UInt8.self)
        else { throw CLIError(message: "Could not allocate atlas coverage preview.") }
        canvas.draw(original, in: CGRect(x: 0, y: 0, width: width, height: height))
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
            image: NSImage(cgImage: output, size: NSSize(width: width, height: height)),
            statistics: TextureAtlasStatistics(
                width: width, height: height, coveredTexels: covered, paddingTexels: padding,
                gutterPixels: gutter == nil ? nil : radius,
                chartCount: artifact.chartCount, texelsPerWorldUnit: artifact.texelsPerWorldUnit,
                reusedIslandCount: artifact.reusedIslandCount, sharedSwatchCount: artifact.sharedSwatchCount,
                metricScale: metricScale))
    }

    private static func coverage(surface: Surface, uvs: [[Double]], width: Int, height: Int) throws -> [UInt8] {
        var mask = [UInt8](repeating: 0, count: width * height)
        for (index, face) in surface.faces.enumerated() {
            if index % 1024 == 0 { try Task.checkCancellation() }
            guard face.count == 3, face.allSatisfy({ $0 >= 0 && $0 < uvs.count }) else {
                throw CLIError(message: "Atlas contains an invalid triangle.")
            }
            let points = face.map { uvs[$0] }
            guard points.allSatisfy({ $0.count >= 2 && $0[0].isFinite && $0[1].isFinite }) else {
                throw CLIError(message: "Atlas contains invalid UV coordinates.")
            }
            let a = CGPoint(x: points[0][0] * Double(width), y: points[0][1] * Double(height))
            let b = CGPoint(x: points[1][0] * Double(width), y: points[1][1] * Double(height))
            let c = CGPoint(x: points[2][0] * Double(width), y: points[2][1] * Double(height))
            try fillTriangle(a, b, c, width: width, height: height, mask: &mask)
        }
        return mask
    }

    private static func fillTriangle(
        _ a: CGPoint, _ b: CGPoint, _ c: CGPoint, width: Int, height: Int, mask: inout [UInt8]
    ) throws {
        let determinant = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y)
        guard determinant.isFinite, abs(determinant) > 1e-12 else { return }
        let left = Int(max(0, min(Double(width), ceil(min(a.x, b.x, c.x) - 0.5))))
        let right = Int(max(-1, min(Double(width - 1), floor(max(a.x, b.x, c.x) - 0.5))))
        let top = Int(max(0, min(Double(height), ceil(min(a.y, b.y, c.y) - 0.5))))
        let bottom = Int(max(-1, min(Double(height - 1), floor(max(a.y, b.y, c.y) - 0.5))))
        guard left <= right, top <= bottom else { return }
        let stepA = (b.y - c.y) / determinant
        let stepB = (c.y - a.y) / determinant
        // UVs and decoded image rows both start at the top. Rasterize pixel
        // centres directly: Quartz paths use a bottom-left origin and a different
        // edge-coverage rule, which flips the mask and inflates tiny triangles.
        for y in top...bottom {
            if y % 128 == 0 { try Task.checkCancellation() }
            let py = Double(y) + 0.5 - c.y
            let px = Double(left) + 0.5 - c.x
            var wa = ((b.y - c.y) * px + (c.x - b.x) * py) / determinant
            var wb = ((c.y - a.y) * px + (a.x - c.x) * py) / determinant
            for x in left...right {
                if wa >= -1e-9, wb >= -1e-9, wa + wb <= 1 + 1e-9 { mask[y * width + x] = 1 }
                wa += stepA
                wb += stepB
            }
        }
    }

    private static func dilate(_ mask: [UInt8], width: Int, height: Int, radius: Int) throws -> [UInt8] {
        if radius == 0 { return mask }
        var horizontal = [UInt8](repeating: 0, count: mask.count)
        for y in 0..<height {
            try Task.checkCancellation()
            let row = y * width
            var count = (0...min(radius, width - 1)).reduce(0) { $0 + (mask[row + $1] == 0 ? 0 : 1) }
            for x in 0..<width {
                horizontal[row + x] = count > 0 ? 1 : 0
                if x >= radius, mask[row + x - radius] != 0 { count -= 1 }
                if x + radius + 1 < width, mask[row + x + radius + 1] != 0 { count += 1 }
            }
        }
        var padded = [UInt8](repeating: 0, count: mask.count)
        var counts = [Int](repeating: 0, count: width)
        for y in 0...min(radius, height - 1) {
            for x in 0..<width { counts[x] += Int(horizontal[y * width + x]) }
        }
        for y in 0..<height {
            try Task.checkCancellation()
            for x in 0..<width {
                padded[y * width + x] = counts[x] > 0 ? 1 : 0
                if y >= radius { counts[x] -= Int(horizontal[(y - radius) * width + x]) }
                if y + radius + 1 < height { counts[x] += Int(horizontal[(y + radius + 1) * width + x]) }
            }
        }
        return padded
    }
}
