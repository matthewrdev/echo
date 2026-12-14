import Foundation

struct ArtifactStorageGroup: Identifiable {
    let id: String
    let items: [StoredArtifact]
    let bytes: Int64

    var title: String {
        PipelineStage(rawValue: id)?.shortTitle ?? id
    }

    var sectionTitle: String {
        let count = items.count == 1 ? "1 artifact" : "\(items.count.formatted()) artifacts"
        return "\(title) · \(count) · \(size)"
    }

    var size: String {
        ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    static func breakdown(_ inventory: ArtifactStorageInventory) -> [Self] {
        let grouped = Dictionary(grouping: inventory.artifacts) { item in
            step(for: item.stage)
        }
        var groups = grouped.map { key, items in
            Self(id: key, items: items.sorted { $0.bytes > $1.bytes }, bytes: items.reduce(0) { $0 + $1.bytes })
        }
        let remainder = inventory.bytes - groups.reduce(0) { $0 + $1.bytes }
        if remainder > 0 {
            groups.append(Self(id: "Runs & temporary files", items: [], bytes: remainder))
        }
        return groups.sorted { $0.bytes == $1.bytes ? $0.id < $1.id : $0.bytes > $1.bytes }
    }

    private static func step(for stage: String) -> String {
        switch stage {
        case "feature-image": return "features"
        case "match-pair": return "matching"
        case "cliff-depth-image": return "depth"
        case "semantic-image", "semantics": return "Semantics"
        default:
            let prefix = String(stage.prefix { $0 != "-" })
            return PipelineStage(rawValue: prefix)?.rawValue ?? stage
        }
    }

    func matching(_ query: String) -> Self? {
        guard !items.isEmpty else { return nil }
        guard !query.isEmpty, !title.localizedCaseInsensitiveContains(query) else { return self }
        let matches = items.filter {
            $0.path.localizedCaseInsensitiveContains(query)
                || $0.runs.contains { $0.localizedCaseInsensitiveContains(query) }
        }
        guard !matches.isEmpty else { return nil }
        return Self(id: id, items: matches, bytes: matches.reduce(0) { $0 + $1.bytes })
    }
}
