import EchoAtlas
import EchoMobile
import UIKit

struct MobileAtlasPresentation {
    let image: UIImage
    let coverage: UIImage
    let edges: UIImage?
    let semantics: TextureAtlasSemantics?
    let statistics: TextureAtlasStatistics
    let artifact: MobileAtlasArtifact
    let sampled: Bool
    let width: Int
    let height: Int

    static func load(_ saved: SavedDesktopReview) throws -> MobileAtlasPresentation {
        let mesh = try MobileMeshReader().read(StageArtifactView.path(.texture, in: saved))
        guard let image = UIImage(data: mesh.texture), let original = image.cgImage else {
            throw MobileError("Cannot open the model's texture atlas.")
        }
        let metadata = saved.directory.appendingPathComponent("stages/texture.json")
        let artifact = try MobileAtlasArtifact.read(
            mesh: mesh, metadata: FileManager.default.fileExists(atPath: metadata.path) ? metadata : nil,
            width: original.width)
        let geometry = MobileAtlasGeometry(mesh: mesh)
        // Keep analysis memory bounded on phones; report samples explicitly for large atlases.
        let scale = min(1, 2048 / Double(max(original.width, original.height)))
        let width = max(1, Int(Double(original.width) * scale))
        let height = max(1, Int(Double(original.height) * scale))
        let coverage = try TextureAtlasCoverageRaster.render(
            surface: geometry, artifact: artifact, image: original, width: width, height: height,
            gutter: artifact.gutterPixels.map { Int(ceil(Double($0) * scale)) },
            metricScale: saved.review.georeferenced)
        let semantics = try artifact.semanticLabels.map {
            try TextureAtlasSemanticRaster.render(
                surface: geometry, uvs: artifact.uvs, labels: $0, width: width, height: height)
        }
        let paths = try TextureAtlasWireframe.paths(
            surface: geometry, uvs: artifact.uvs, width: original.width, height: original.height)
        try Task.checkCancellation()
        let edges = TextureAtlasWireframeRaster.render(
            paths: paths, visible: CGRect(x: 0, y: 0, width: original.width, height: original.height),
            pixelsPerUnit: min(1, 4096 / Double(max(original.width, original.height))))
        return MobileAtlasPresentation(
            image: image, coverage: UIImage(cgImage: coverage.image), edges: edges.map { UIImage(cgImage: $0) },
            semantics: semantics, statistics: coverage.statistics, artifact: artifact, sampled: scale < 1,
            width: original.width, height: original.height)
    }

    func image(for mode: TextureAtlasViewMode) -> UIImage {
        let base = mode == .coverage || mode == .coverageUVs ? coverage : image
        let overlay = mode == .semantics ? semantics.map { UIImage(cgImage: $0.overlay) } : edges
        guard mode == .uvs || mode == .coverageUVs || mode == .semantics, let overlay else { return base }
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let size = overlay.size
        return UIGraphicsImageRenderer(size: size, format: format).image { _ in
            base.draw(in: CGRect(origin: .zero, size: size))
            overlay.draw(in: CGRect(origin: .zero, size: size))
        }
    }
}
