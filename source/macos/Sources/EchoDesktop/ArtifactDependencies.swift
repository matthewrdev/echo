import Foundation

// One collection per synchronous read. Derived caches also depend on every file the decoder opened.
final class ArtifactDependencies {
    private(set) var files: [ArtifactFileVersion] = []

    func record(_ file: URL) {
        files.append(ArtifactFileVersion(file: file))
    }

    func include(_ versions: [ArtifactFileVersion]) {
        files.append(contentsOf: versions)
    }
}
