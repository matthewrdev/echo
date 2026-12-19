struct CachedFusionArtifact {
    let files: [ArtifactFileVersion]
    let volume: FusedVolume
    let bounds: FusionVolumeBounds
    var surface: FusionSurface?
}
