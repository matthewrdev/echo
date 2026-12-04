import EchoRendering
import Foundation

final class StandaloneModelReader: StandaloneModelReading {
    private let glb: GlbAssetReader
    private let scenes: NativeSceneFactory

    init(glb: GlbAssetReader, scenes: NativeSceneFactory) {
        self.glb = glb
        self.scenes = scenes
    }

    func load(_ url: URL) async throws -> ArtifactPresentation {
        let scoped = url.startAccessingSecurityScopedResource()
        defer {
            if scoped { url.stopAccessingSecurityScopedResource() }
        }
        try Task.checkCancellation()
        let asset = try glb.read(url)
        try Task.checkCancellation()
        let metadata = readMetadata(beside: url)
        let reconstruction = metadata.map { value in
            ReconstructionScene(
                frame: value.axisConvention, origin: nil, cameras: value.validCameras,
                points: [], unplaced: [], warnings: [])
        }
        let scene = scenes.make(
            reconstruction: reconstruction, points: [], photos: [], root: url.deletingLastPathComponent(),
            surface: asset.surface, uvs: asset.uvs, texture: asset.image)
        return ArtifactPresentation(
            title: url.lastPathComponent,
            detail: "\(asset.surface.faces.count.formatted()) triangles · exported GLB",
            scene: scene, sceneIdentity: url.standardizedFileURL.path, metricScale: metadata?.referenced ?? false)
    }
    private func readMetadata(beside url: URL) -> ExportedModelMetadata? {
        let sidecar = url.deletingPathExtension().appendingPathExtension("geo.json")
        guard let size = try? sidecar.resourceValues(forKeys: [.fileSizeKey]).fileSize,
            size <= 8 * 1024 * 1024, let data = try? Data(contentsOf: sidecar),
            let metadata = try? JSONDecoder().decode(ExportedModelMetadata.self, from: data),
            metadata.schemaVersion == 1, metadata.axisConvention == "X east, Y up, Z south"
        else { return nil }
        return metadata
    }
}
