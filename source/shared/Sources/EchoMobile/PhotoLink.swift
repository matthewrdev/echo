public struct PhotoLink: Codable, Sendable, Identifiable {
    public let a: String
    public let b: String
    public let reasons: [String]
    public let sequenceGap: Int?
    public let distanceMetres: Double?
    public let overlapScore: Double?
    public let matches: Int
    public let inliers: Int?
    public var id: String { a + ":" + b }

    var selection: String {
        reasons.map { reason in
            switch reason {
            case "gps": "GPS"
            case "crossPass": "Different elevation or tilt"
            case "frustum": "Overlapping views"
            default: reason.capitalized
            }
        }.joined(separator: " · ")
    }
}
