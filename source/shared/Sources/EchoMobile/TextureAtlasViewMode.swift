public enum TextureAtlasViewMode: String, CaseIterable {
    case atlas = "Atlas"
    case coverage = "Coverage"
    case uvs = "UVs"
    case coverageUVs = "Coverage + UVs"
    case semantics = "Semantics"

    /// Semantics needs the run's saved labels, so standalone GLB atlases skip it.
    public func next(semanticsAvailable: Bool) -> TextureAtlasViewMode {
        switch self {
        case .atlas: return .coverage
        case .coverage: return .uvs
        case .uvs: return .coverageUVs
        case .coverageUVs: return semanticsAvailable ? .semantics : .atlas
        case .semantics: return .atlas
        }
    }

    public var symbol: String {
        switch self {
        case .atlas: return "photo"
        case .coverage: return "square.dashed.inset.filled"
        case .uvs: return "triangle"
        case .coverageUVs: return "square.on.square"
        case .semantics: return "tag"
        }
    }

    public func help(semanticsAvailable: Bool) -> String {
        let description: String
        switch self {
        case .atlas: description = "Atlas: baked texture"
        case .coverage: description = "Coverage: mapped surface, padding and unused space"
        case .uvs: description = "UVs: triangle edges over the texture"
        case .coverageUVs: description = "Coverage and UV triangle edges over the texture"
        case .semantics: description = "Semantics: every triangle coloured by its detected class"
        }
        return "\(description). Click to show \(next(semanticsAvailable: semanticsAvailable).rawValue)."
    }
}
