import EchoRendering
import Foundation

final class ArtifactJSONReader {
    private let cache = NSCache<NSString, CachedJSONArtifact>()

    init() {
        cache.totalCostLimit = 128 * 1024 * 1024
        cache.countLimit = 4096
    }

    func read<T: Decodable>(_ file: URL) throws -> T {
        try Task.checkCancellation()
        let version = ArtifactFileVersion(file: file)
        let key = "\(T.self):\(file.path)" as NSString
        if let cached = cache.object(forKey: key), cached.version == version, let value = cached.value as? T {
            return value
        }
        let data = try Data(contentsOf: file, options: .mappedIfSafe)
        var value: T
        if T.self == AlignmentPreview.self {
            guard let preview = try AlignmentPreviewReader().read(data) as? T else {
                throw CLIError(message: "Invalid sparse preview type")
            }
            value = preview
        } else if T.self == DenseCloudReport.self {
            guard let report = try PackedPreviewReader().cloud(data) as? T else {
                throw CLIError(message: "Invalid dense cloud report type")
            }
            value = report
        } else if T.self == FusionPreview.self {
            guard let preview = try PackedPreviewReader().fusion(data) as? T else {
                throw CLIError(message: "Invalid fusion preview type")
            }
            value = preview
        } else if T.self == FeatureSet.self || T.self == ImagePair.self || T.self == ImagePairSummary.self {
            value = try MatchingArtifactReader().read(file, metadata: data)
        } else if T.self == Surface.self || T.self == FusedVolume.self || T.self == DepthMap.self
            || T.self == SkyProbabilityMap.self || T.self == SemanticProbabilityMap.self
            || T.self == ReconstructionScene.self || T.self == ReconstructionMetadata.self
        {
            value = try BulkArtifactReader().read(file, metadata: data)
        } else {
            value = try JSONDecoder().decode(T.self, from: data)
        }
        if let texture = value as? TextureArtifact {
            for path in [texture.meshFile, texture.uvsFile] {
                guard !path.isEmpty, URL(fileURLWithPath: path).lastPathComponent == path, path != ".", path != ".."
                else {
                    throw CLIError(message: "Invalid texture artifact path")
                }
            }
            let coordinates = file.deletingLastPathComponent().appendingPathComponent(texture.uvsFile)
            let uvs: [[Double]] = try BulkArtifactReader().read(coordinates, metadata: Data(contentsOf: coordinates))
            var populated = texture
            populated.uvs = uvs
            guard let resolved = populated as? T
            else {
                throw CLIError(message: "Invalid texture artifact type")
            }
            value = resolved
        }
        // Summaries retain no sample arrays. Reserve more than the input size for decoded nested arrays.
        let cost: Int
        switch value {
        case let preview as AlignmentPreview:
            cost = preview.scene.points.count * 256 + data.count
        case let scene as ReconstructionScene:
            cost = scene.points.count * 256 + data.count
        case let surface as Surface:
            cost = surface.vertices.count * 96 + surface.faces.count * 80 + surface.sourceImages.count * 32
        case let volume as FusedVolume:
            cost = volume.samples.count * 64
        case let texture as TextureArtifact:
            cost = texture.uvs.count * 80
        case let map as DepthMap:
            cost = map.depth.count * 8
        case let sky as SkyProbabilityMap:
            cost = sky.sky.count
        default:
            cost = T.self == ImagePairSummary.self || T.self == ReconstructionMetadata.self ? 4096 : data.count * 2
        }
        cache.setObject(CachedJSONArtifact(version: version, value: value), forKey: key, cost: cost)
        return value
    }
}
