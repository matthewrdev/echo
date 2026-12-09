import AppKit

struct DepthImagePresentation {
    let identity: String
    let overlay: NSImage
    let photograph: NSImage?
    let map: DepthMap
    let quality: DepthQualitySummary
    let isMetric: Bool
    let semantics: SemanticProbabilityMap?

    init(
        identity: String, overlay: NSImage, photograph: NSImage?, map: DepthMap, isMetric: Bool = false,
        quality: DepthQualitySummary? = nil, semantics: SemanticProbabilityMap? = nil
    ) {
        self.identity = identity
        self.overlay = overlay
        self.photograph = photograph
        self.map = map
        self.quality = quality ?? DepthQualitySummary(map: map)
        self.isMetric = isMetric
        self.semantics = semantics
    }

    /// Semantic evidence under a depth-map pixel, sampled at the same photograph position.
    func semanticSample(at point: CGPoint) -> SemanticSample? {
        guard let semantics, map.width > 0, map.height > 0 else { return nil }
        return semantics.sample(u: Double(point.x) / Double(map.width), v: Double(point.y) / Double(map.height))
    }
}
