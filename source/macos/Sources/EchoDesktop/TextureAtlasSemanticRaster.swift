import AppKit
import EchoRendering

/// Colours each triangle by its semantic class and darkens padding and gaps,
/// at the coverage raster's resolution.
enum TextureAtlasSemanticRaster {
    static func render(
        surface: Surface, uvs: [[Double]], labels: [SemanticLabel], width: Int, height: Int
    ) throws -> TextureAtlasSemantics {
        guard width > 0, height > 0, uvs.count == surface.vertices.count, labels.count == surface.faces.count,
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else {
            throw CLIError(message: "Cannot draw atlas semantics.")
        }
        // Saved UVs start at the top left; CoreGraphics starts at the bottom left.
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: CGFloat(width), y: -CGFloat(height))
        context.setFillColor(CGColor(gray: 0, alpha: 0.75))
        context.fill(CGRect(x: 0, y: 0, width: 1, height: 1))
        var counts: [SemanticLabel: Int] = [:]
        for label in SemanticLabel.allCases {
            let colour = label.colour
            // Clear first so every class shows at the same strength over the photo.
            context.setBlendMode(.clear)
            _ = try fill(context, surface: surface, uvs: uvs) { labels[$0] == label }
            context.setBlendMode(.normal)
            context.setFillColor(
                CGColor(
                    red: CGFloat(colour.x) / 255, green: CGFloat(colour.y) / 255, blue: CGFloat(colour.z) / 255,
                    alpha: 0.7))
            counts[label] = try fill(context, surface: surface, uvs: uvs) { labels[$0] == label }
        }
        guard let image = context.makeImage() else { throw CLIError(message: "Cannot draw atlas semantics.") }
        let total = max(1, counts.values.reduce(0, +))
        return TextureAtlasSemantics(
            overlay: NSImage(cgImage: image, size: NSSize(width: width, height: height)),
            fractions: counts.mapValues { Double($0) / Double(total) })
    }

    /// Fills the selected triangles in small batches; one path holding every
    /// triangle makes Quartz's fill dramatically slower.
    private static func fill(
        _ context: CGContext, surface: Surface, uvs: [[Double]], include: (Int) -> Bool
    ) throws -> Int {
        var count = 0
        var path = CGMutablePath()
        for (index, face) in surface.faces.enumerated() where include(index) {
            if index.isMultiple(of: 4096) { try Task.checkCancellation() }
            guard face.count == 3, face.allSatisfy({ uvs.indices.contains($0) && uvs[$0].count >= 2 }) else {
                continue
            }
            path.move(to: CGPoint(x: uvs[face[0]][0], y: uvs[face[0]][1]))
            path.addLine(to: CGPoint(x: uvs[face[1]][0], y: uvs[face[1]][1]))
            path.addLine(to: CGPoint(x: uvs[face[2]][0], y: uvs[face[2]][1]))
            path.closeSubpath()
            count += 1
            if count.isMultiple(of: 256) {
                context.addPath(path)
                context.fillPath()
                path = CGMutablePath()
            }
        }
        if !path.isEmpty {
            context.addPath(path)
            context.fillPath()
        }
        return count
    }
}
