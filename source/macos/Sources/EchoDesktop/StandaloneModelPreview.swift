import AppKit
import EchoDensity
import EchoRendering
import SceneKit

enum StandaloneModelPreview {
    static func geometry(_ asset: GlbAsset, mode: MeshViewMode, density: TexelDensity? = nil) async throws
        -> SCNGeometry
    {
        try Task.checkCancellation()
        let geometry = SurfaceGeometryBuilder().make(
            surface: asset.surface, uvs: asset.uvs, texture: asset.image, mode: mode, density: density)
        try Task.checkCancellation()
        return geometry
    }

    static func atlas(_ asset: GlbAsset) async throws -> TextureAtlasPresentation {
        try Task.checkCancellation()
        guard let image = asset.image.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
            throw CLIError(message: "Cannot decode the GLB texture image.")
        }
        // Bound analysis memory while retaining the original image for zoomed inspection.
        let scale = min(1, 2048 / Double(max(image.width, image.height)))
        let width = max(1, Int(Double(image.width) * scale))
        let height = max(1, Int(Double(image.height) * scale))
        let artifact = TextureArtifact(
            uvs: asset.uvs, size: width, meshFile: nil, chartCount: nil, coverageFraction: nil)
        let coverage = try TextureAtlasCoverageRaster.render(
            surface: asset.surface, artifact: artifact, image: asset.image, width: width, height: height,
            gutter: nil, metricScale: false)
        let paths = try TextureAtlasWireframe.paths(
            surface: asset.surface, uvs: asset.uvs, width: width, height: height)
        return TextureAtlasPresentation(
            image: asset.image, coverage: coverage, triangles: paths, coverageIsSampled: scale < 1)
    }
}
