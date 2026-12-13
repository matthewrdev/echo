import Foundation

public enum CoverageMetric: String, CaseIterable, Identifiable, Sendable {
    case density = "Density"
    case photoCount = "Photo count"
    case viewingAngle = "Viewing angle"
    case confidence = "Confidence"
    public var id: String { rawValue }
    public var explanation: String {
        switch self {
        case .density:
            return
                "Relative saved-point count in 3D cells. Preview sampling affects density; this is not an accuracy score."
        case .photoCount:
            return "Recorded photos supporting each saved point: red 1, orange 2, green 3+. Gray means unknown."
        case .viewingAngle:
            return "Largest recorded viewing-angle separation: red <5°, orange <15°, green ≥15°. Gray means unknown."
        case .confidence:
            return
                "Saved dense-cloud consistency: red <0.33, orange <0.66, green ≥0.66. This is agreement between tested views, not a probability of accuracy. Gray means unavailable."
        }
    }
}
