enum TextureAtlasViewMode: String, CaseIterable {
    case atlas = "Atlas"
    case coverage = "Coverage"
    case uvs = "UVs"
    case coverageUVs = "Coverage + UVs"

    var next: TextureAtlasViewMode {
        switch self {
        case .atlas: return .coverage
        case .coverage: return .uvs
        case .uvs: return .coverageUVs
        case .coverageUVs: return .atlas
        }
    }

    var symbol: String {
        switch self {
        case .atlas: return "photo"
        case .coverage: return "square.dashed.inset.filled"
        case .uvs: return "triangle"
        case .coverageUVs: return "square.on.square"
        }
    }

    var help: String {
        let description: String
        switch self {
        case .atlas: description = "Atlas: baked texture"
        case .coverage: description = "Coverage: mapped surface, padding and unused space"
        case .uvs: description = "UVs: triangle edges over the texture"
        case .coverageUVs: description = "Coverage and UV triangle edges over the texture"
        }
        return "\(description). Click to show \(next.rawValue)."
    }
}
