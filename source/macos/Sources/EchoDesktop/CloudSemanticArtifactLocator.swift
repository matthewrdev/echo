import Foundation

/// Finds a run's dense-cloud semantic grid. Newer runs record it; older runs only
/// left it in the store, where its lineage names the run's cloud and photo labels.
struct CloudSemanticArtifactLocator {
    func grid(run: RunData, root: URL) -> URL? {
        if let path = run.artifacts["cloud-semantics"] {
            return root.appendingPathComponent(path).appendingPathComponent("grid.bin")
        }
        guard let cloud = run.artifacts["cloud"], let semantics = run.artifacts["semantics"] else { return nil }
        let store = root.appendingPathComponent("artifacts/cloud-semantics")
        let folders =
            (try? FileManager.default.contentsOfDirectory(
                at: store, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles])) ?? []
        for folder in folders.sorted(by: { $0.path < $1.path }) {
            let grid = folder.appendingPathComponent("grid.bin")
            guard FileManager.default.fileExists(atPath: grid.path),
                let lineage = try? String(
                    contentsOf: folder.appendingPathComponent("processing.json"), encoding: .utf8),
                lineage.contains("\"\(cloud)\""), lineage.contains("\"\(semantics)\"")
            else { continue }
            return grid
        }
        return nil
    }
}
