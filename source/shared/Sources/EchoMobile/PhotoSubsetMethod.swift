public enum PhotoSubsetMethod: String, Codable, CaseIterable, Identifiable, Sendable {
    case coverage = "Coverage"
    case likeness = "Trim similar"
    case evenlySpaced = "Even spacing"

    public var id: String { rawValue }
}
