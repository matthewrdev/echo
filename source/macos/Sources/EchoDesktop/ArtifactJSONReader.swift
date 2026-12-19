import EchoRendering
import Foundation

final class ArtifactJSONReader {
    private let cache = NSCache<NSString, CachedJSONArtifact>()

    init() {
        cache.totalCostLimit = 128 * 1024 * 1024
        cache.countLimit = 4096
    }

    func features(_ file: URL) throws -> FeatureSet {
        try cached(file) { try MatchingArtifactReader(dependencies: $1).features(file, metadata: $0) }
    }

    func pair(_ file: URL) throws -> ImagePair {
        try cached(file) { try MatchingArtifactReader(dependencies: $1).pair(file, metadata: $0) }
    }

    func read<T: Decodable>(_ file: URL, dependencies: ArtifactDependencies? = nil) throws -> T {
        try cached(file, parent: dependencies) { data, inputs in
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
            } else if T.self == Surface.self || T.self == FusedVolume.self || T.self == DepthMap.self
                || T.self == SkyProbabilityMap.self || T.self == SemanticProbabilityMap.self
                || T.self == ReconstructionScene.self || T.self == ReconstructionMetadata.self
            {
                value = try BulkArtifactReader(dependencies: inputs).read(file, metadata: data)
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
                inputs.record(coordinates)
                let uvs: [[Double]] = try BulkArtifactReader(dependencies: inputs).read(
                    coordinates, metadata: Data(contentsOf: coordinates))
                var populated = texture
                populated.uvs = uvs
                guard let resolved = populated as? T
                else {
                    throw CLIError(message: "Invalid texture artifact type")
                }
                value = resolved
            }
            return value
        }
    }

    private func cached<T>(
        _ file: URL, parent: ArtifactDependencies? = nil, decode: (Data, ArtifactDependencies) throws -> T
    ) throws -> T {
        try Task.checkCancellation()
        let key = "\(T.self):\(file.path)" as NSString
        if let cached = cache.object(forKey: key), cached.files.allSatisfy(\.isCurrent), let value = cached.value as? T
        {
            parent?.include(cached.files)
            return value
        }
        let inputs = ArtifactDependencies()
        defer { parent?.include(inputs.files) }
        inputs.record(file)
        let data = try Data(contentsOf: file, options: .mappedIfSafe)
        let value = try decode(data, inputs)
        // Summaries retain no sample arrays. Reserve more than the input size for decoded nested arrays.
        let cost: Int
        switch value {
        case let preview as AlignmentPreview:
            cost = preview.scene.points.count * 256 + data.count
        case let scene as ReconstructionScene:
            cost = scene.points.count * 256 + data.count
        case let surface as Surface:
            cost = surface.vertices.count * 96 + surface.faces.count * 80 + surface.sourceImages.count * 32
        case let features as FeatureSet:
            let buffer = features.features.first?.descriptor.data ?? features.lines.first?.descriptor.data
            cost = (buffer?.count ?? 0) + features.features.count * 64 + features.lines.count * 112
        case let pair as ImagePair:
            cost = pair.matches.count * 192 + pair.lineMatches.count * 256 + data.count
        case let volume as FusedVolume:
            cost = volume.samples.count * 64
        case let texture as TextureArtifact:
            cost = texture.uvs.count * 80
        case let map as DepthMap:
            cost = map.depth.count * 8
        case let sky as SkyProbabilityMap:
            cost = sky.sky.count
        case let labels as SemanticProbabilityMap:
            cost = labels.sky.count + labels.vegetation.count + labels.rock.count
        default:
            cost = T.self == ReconstructionMetadata.self ? 4096 : data.count * 2
        }
        cache.setObject(CachedJSONArtifact(files: inputs.files, value: value), forKey: key, cost: cost)
        return value
    }
}
