import Foundation

struct CloudSemanticArtifactLocator {
    func grid(run: RunData, root: URL) -> URL? {
        run.artifacts["cloud-semantics"].map { root.appendingPathComponent($0).appendingPathComponent("grid.bin") }
    }
}
