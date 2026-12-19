import Foundation

final class DepthMapReader {
    func read(_ file: URL, dependencies: ArtifactDependencies? = nil) throws -> DepthMap {
        try Task.checkCancellation()
        dependencies?.record(file)
        return try BulkArtifactReader(dependencies: dependencies).read(
            file, metadata: Data(contentsOf: file, options: .mappedIfSafe))
    }
}
