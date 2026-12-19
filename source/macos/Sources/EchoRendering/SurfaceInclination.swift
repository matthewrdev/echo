import Foundation
import simd

package enum SurfaceInclination {
    package static func colour(normal: SIMD3<Double>) -> SIMD3<Float> {
        let length = simd_length(normal)
        guard length > 0, length.isFinite else { return SIMD3(repeating: 0.45) }
        let angle = acos(max(-1, min(1, normal.y / length))) * 180 / Double.pi
        switch angle {
        case ..<85: return SIMD3(0.12, 0.74, 0.93)
        case ...95: return SIMD3(1, 0.88, 0.2)
        case ..<150: return SIMD3(1, 0.28, 0.11)
        default: return SIMD3(0.75, 0.17, 0.98)
        }
    }
}
