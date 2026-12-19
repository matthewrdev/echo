import Foundation

struct ProjectCloneSelection {
    var artifacts: [StoredArtifact] = []
    var selected: Set<String> = []

    var exports: Set<String> {
        Set(artifacts.filter { $0.stage == "export" }.map(\.path))
    }

    var included: Set<String> {
        let byPath = Dictionary(uniqueKeysWithValues: artifacts.map { ($0.path, $0) })
        var result = selected
        var pending = Array(selected)
        while let path = pending.popLast() {
            for dependency in byPath[path]?.dependencies ?? [] {
                if result.insert(dependency).inserted { pending.append(dependency) }
            }
        }
        return result
    }

    var bytes: Int64 {
        let paths = included
        return artifacts.filter { paths.contains($0.path) }.reduce(0) { $0 + $1.bytes }
    }
}
