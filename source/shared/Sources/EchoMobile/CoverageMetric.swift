import Foundation

public enum CoverageMetric: String, CaseIterable, Identifiable, Sendable {
    case density = "Density"
    case photoCount = "Photo count"
    case viewingAngle = "Viewing angle"
    case localPhotos = "Local photo support"
    case resolution = "Source resolution"
    case confidence = "Confidence"
    public var id: String { rawValue }
    public var explanation: String {
        switch self {
        case .density:
            return
                "Relative saved-point count in 3D cells. Preview sampling affects density."
        case .photoCount:
            return "Recorded photos supporting each saved point: red 1, orange 2, green 3+. Gray means unknown."
        case .viewingAngle:
            return
                "Largest angle between recorded camera directions at each sample. red <5°, orange <15°, green ≥15°. Gray means unknown."
        case .localPhotos:
            return
                "Distinct contributing photos per 3D cell. Red 1–2, orange 3–4, green 5+. Nearby points may lie on different surfaces."
        case .resolution:
            return
                "Estimated source detail at the point using focal length divided by range. The second-best supporting image sets the band. Red below 10 px/m, orange 10 to under 25, green 25+. Oblique surfaces may resolve less."
        case .confidence:
            return
                "Saved dense-cloud consistency: red <0.33, orange <0.66, green ≥0.66. This is agreement between tested views, not a probability of accuracy. Gray means unavailable."
        }
    }
}
