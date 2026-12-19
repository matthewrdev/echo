import Foundation

struct ModelPlacement {
    let pivot: SIMD3<Float>
    let tabletopScale: Float
    let metric: Bool

    init?(minimum: SIMD3<Float>, maximum: SIMD3<Float>, metric: Bool) {
        let size = maximum - minimum
        let extent = max(size.x, size.y, size.z)
        guard size.x >= 0, size.y >= 0, size.z >= 0, extent > 0, extent.isFinite, (0.6 / extent).isFinite else {
            return nil
        }
        pivot = minimum + SIMD3(size.x * 0.5, 0, size.z * 0.5)
        tabletopScale = 0.6 / extent
        self.metric = metric
    }

    func scale(fullSize: Bool) -> Float {
        fullSize && metric ? 1 : tabletopScale
    }
}
