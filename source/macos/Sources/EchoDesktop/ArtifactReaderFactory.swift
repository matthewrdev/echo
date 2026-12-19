import EchoRendering

struct ArtifactReaderFactory {
    func make(json: ArtifactJSONReader = ArtifactJSONReader()) -> SavedArtifactReader {
        let scenes = NativeSceneFactory()
        let images = ArtifactImageRenderer()
        return SavedArtifactReader(
            scenes: scenes, images: images, glb: GlbAssetReader(), featureMatches: FeatureMatchIndexer(json: json),
            depths: SavedDepthArtifactReader(maps: DepthMapReader(), images: images, json: json),
            fusion: SavedFusionArtifactReader(json: json, scenes: scenes), json: json)
    }
}
