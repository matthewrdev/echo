import AppKit

actor SavedDepthArtifactReader {
    private let json: ArtifactJSONReader
    private let maps: DepthMapReader
    private let images: ArtifactImageRenderer
    private var cache: [CachedDepthArtifact] = []

    init(maps: DepthMapReader, images: ArtifactImageRenderer, json: ArtifactJSONReader = ArtifactJSONReader()) {
        self.json = json
        self.maps = maps
        self.images = images
    }

    func load(root: URL, run: RunData, unit: ArtifactUnit?, mode: String) throws -> ArtifactPresentation {
        try Task.checkCancellation()
        guard let unit, let photoID = unit.imageIDs.first,
            let photo = run.snapshot.images.first(where: { $0.id == photoID })
        else { throw CLIError(message: "Select a saved depth image.") }
        let photograph = root.appendingPathComponent(photo.source)
        let alignment = run.artifacts["alignment"].map {
            root.appendingPathComponent($0).appendingPathComponent("scene.json")
        }
        let semanticIndex = run.artifacts["semantics"].map {
            root.appendingPathComponent($0).appendingPathComponent("units.json")
        }
        let semanticUnits: [String: String]? = try readOptional(semanticIndex)
        let semanticFile = semanticUnits?[photoID].map {
            root.appendingPathComponent($0).appendingPathComponent("semantics.json")
        }
        let files = ([unit.file, photograph] + [alignment, semanticIndex, semanticFile].compactMap { $0 })

        let artifact: CachedDepthArtifact
        if let index = cache.firstIndex(where: { $0.inputs == files && $0.files.allSatisfy(\.isCurrent) }) {
            artifact = cache.remove(at: index)
        } else {
            artifact = try read(
                file: unit.file, photograph: photograph, alignment: alignment, semanticFile: semanticFile, files: files)
        }
        guard artifact.depth.map.imageId == photoID else {
            throw CLIError(message: "Depth map does not match its photograph.")
        }
        try Task.checkCancellation()
        // Share the maps and source photograph across modes for recently inspected photos.
        cache.insert(artifact, at: 0)
        if cache.count > 3 { cache.removeLast() }
        let depth: DepthImagePresentation
        switch mode {
        case "Confidence": depth = artifact.confidence
        case "Semantics":
            guard let semantics = artifact.semantics else {
                throw CLIError(
                    message: "No saved semantic labels for this photograph. Run the depth stage to classify it.")
            }
            depth = semantics
        default: depth = artifact.depth
        }
        let coverage = depth.quality.surfaceCoverage ?? depth.quality.coverage
        let coverageLabel = depth.quality.hasSkyMask ? "surface coverage" : "whole-image coverage"
        return ArtifactPresentation(
            title: photo.name,
            detail:
                "\(depth.map.width) × \(depth.map.height) · \(coverage.formatted(.percent.precision(.fractionLength(2)))) \(coverageLabel)",
            depthImage: depth)
    }

    private func read(file: URL, photograph: URL, alignment: URL?, semanticFile: URL?, files: [URL]) throws
        -> CachedDepthArtifact
    {
        let dependencies = ArtifactDependencies()
        dependencies.record(photograph)
        let map = try maps.read(file, dependencies: dependencies)
        let image = NSImage(contentsOf: photograph)
        let metadata: ReconstructionMetadata? = try readOptional(alignment, dependencies: dependencies)
        let saved: SemanticProbabilityMap? = try readOptional(semanticFile, dependencies: dependencies)
        let labels = saved?.imageId == map.imageId ? saved : nil
        let sky = labels.map {
            SkyProbabilityMap(imageId: $0.imageId, width: $0.width, height: $0.height, sky: $0.sky)
        }
        let quality = DepthQualitySummary(map: map, sky: sky)
        let depth = try DepthImagePresentation(
            identity: file.path, overlay: images.depth(map, confidence: false), photograph: image,
            map: map, isMetric: metadata?.isMetric ?? false, quality: quality, semantics: labels)
        let confidence = try DepthImagePresentation(
            identity: file.path, overlay: images.depth(map, confidence: true), photograph: image,
            map: map, isMetric: depth.isMetric, quality: depth.quality, semantics: labels)
        let semantics = try labels.map {
            try DepthImagePresentation(
                identity: file.path + "#semantics", overlay: images.semantics($0, width: map.width, height: map.height),
                photograph: image, map: map, isMetric: depth.isMetric, quality: depth.quality, semantics: $0)
        }
        return CachedDepthArtifact(
            inputs: files, files: dependencies.files, depth: depth, confidence: confidence, semantics: semantics)
    }

    private func readOptional<T: Decodable>(_ file: URL?, dependencies: ArtifactDependencies? = nil) throws -> T? {
        guard let file else { return nil }
        do {
            let value: T = try json.read(file, dependencies: dependencies)
            return value
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            return nil
        }
    }
}
