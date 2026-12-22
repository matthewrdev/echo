import AppKit
import EchoDensity
import EchoRendering
import SceneKit

struct StandaloneModelPreview {
    let geometry: SCNGeometry
    let holes: [SurfaceHole]?

    init(_ asset: GlbAsset, mode: MeshViewMode, density: TexelDensity? = nil) async throws {
        try Task.checkCancellation()
        holes = try mode.detectHoles(in: asset.surface)
        geometry = SurfaceGeometryBuilder().make(
            surface: asset.surface, uvs: asset.uvs, texture: asset.image, mode: mode, density: density, holes: holes)
        try Task.checkCancellation()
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
            uvs: asset.uvs, size: width, chartCount: nil, coverageFraction: nil)
        let coverage = try TextureAtlasCoverageRaster.render(
            surface: asset.surface, artifact: artifact, image: asset.image, width: width, height: height,
            gutter: nil, metricScale: false)
        let paths = try TextureAtlasWireframe.paths(
            surface: asset.surface, uvs: asset.uvs, width: width, height: height)
        return TextureAtlasPresentation(
            image: asset.image, coverage: coverage, triangles: paths, coverageIsSampled: scale < 1)
    }
}
