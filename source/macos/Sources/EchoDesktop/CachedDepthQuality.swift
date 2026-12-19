import Foundation

struct CachedDepthQuality {
    let imageID: String
    let skyFile: URL?
    let files: [ArtifactFileVersion]
    let summary: DepthQualitySummary
}
