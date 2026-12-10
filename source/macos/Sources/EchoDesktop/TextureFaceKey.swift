import Foundation

/// Canonical vertex positions; centroid collisions must never transfer a face label.
struct TextureFaceKey: Hashable {
    let first: SIMD3<Double>
    let second: SIMD3<Double>
    let third: SIMD3<Double>
}
