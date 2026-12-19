import AppKit
import EchoAtlas
import EchoRendering

/// Colours each triangle by its semantic class and darkens padding and gaps,
/// at the coverage raster's resolution.
enum TextureAtlasSemanticRaster {
    static func render(
        surface: Surface, uvs: [[Double]], labels: [SemanticLabel], width: Int, height: Int
    ) throws -> TextureAtlasSemantics {
        let result = try EchoAtlas.TextureAtlasSemanticRaster.render(
            surface: surface, uvs: uvs, labels: labels, width: width, height: height)
        return TextureAtlasSemantics(
            overlay: NSImage(cgImage: result.overlay, size: NSSize(width: width, height: height)),
            fractions: result.fractions)
    }
}
