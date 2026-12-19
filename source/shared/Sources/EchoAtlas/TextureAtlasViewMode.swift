public enum TextureAtlasViewMode: String, CaseIterable {
    case atlas = "Atlas"
    case coverage = "Coverage"
    case uvs = "UVs"
    case coverageUVs = "Coverage + UVs"
    case semantics = "Semantics"

    public static func available(semanticsAvailable: Bool) -> [TextureAtlasViewMode] {
        allCases.filter { $0 != .semantics || semanticsAvailable }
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

    public var help: String {
        switch self {
        case .atlas: return "Show the baked texture"
        case .coverage: return "Show mapped surface, padding and unused space"
        case .uvs: return "Show UV triangle edges over the texture"
        case .coverageUVs: return "Show coverage with UV triangle edges"
        case .semantics: return "Colour triangles by detected class"
        }
    }
}
