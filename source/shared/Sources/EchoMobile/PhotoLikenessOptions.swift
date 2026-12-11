public struct PhotoLikenessOptions: Codable, Equatable, Sendable {
    public var reduceOverlap = true
    public var horizontalPercent = 10.0
    public var altitudePercent = 5.0
    public var directionPercent = 15.0
    public var minimumOverlapPercent = 75.0
    public var minimumSimilarityPercent = 92.0
    public var minimumCaptureLikenessPercent = 65.0

    public init() {}

    public mutating func apply(_ strength: String) {
        self = Self()
        if strength == "Conservative" {
            horizontalPercent = 5
            altitudePercent = 2
            minimumOverlapPercent = 85
            minimumCaptureLikenessPercent = 80
        } else if strength == "Aggressive" {
            horizontalPercent = 20
            altitudePercent = 10
            minimumOverlapPercent = 65
            minimumCaptureLikenessPercent = 50
        }
    }

    public var strength: String {
        for name in ["Conservative", "Balanced", "Aggressive"] {
            var candidate = Self()
            candidate.apply(name)
            if candidate == self { return name }
        }
        return "Custom"
    }
}
