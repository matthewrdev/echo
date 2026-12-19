import AppKit
import EchoAtlas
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
        guard let original = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
            throw CLIError(message: "Could not allocate atlas coverage preview.")
        }
        let result = try EchoAtlas.TextureAtlasCoverageRaster.render(
            surface: surface, artifact: artifact, image: original, width: width, height: height,
            gutter: gutter, metricScale: metricScale)
        return TextureAtlasCoverage(
            image: NSImage(cgImage: result.image, size: NSSize(width: width, height: height)),
            statistics: result.statistics)
    }
}
