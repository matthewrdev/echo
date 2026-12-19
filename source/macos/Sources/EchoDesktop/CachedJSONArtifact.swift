import Foundation

final class CachedJSONArtifact {
    let files: [ArtifactFileVersion]
    let value: Any

    init(files: [ArtifactFileVersion], value: Any) {
        self.files = files
        self.value = value
    }
}
