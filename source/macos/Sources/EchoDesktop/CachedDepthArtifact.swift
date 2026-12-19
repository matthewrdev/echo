import Foundation

struct CachedDepthArtifact {
    let inputs: [URL]
    let files: [ArtifactFileVersion]
    let depth: DepthImagePresentation
    let confidence: DepthImagePresentation
    let semantics: DepthImagePresentation?
}
