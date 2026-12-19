import AppKit

struct ProjectThumbnailCacheEntry {
    let inputs: [URL]
    let versions: [ArtifactFileVersion]
    let image: NSImage
}
