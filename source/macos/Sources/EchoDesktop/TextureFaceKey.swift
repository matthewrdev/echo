import Foundation

/// Quantised face centroid used to match textured faces to mesh faces.
struct TextureFaceKey: Hashable {
    let x: Int64
    let y: Int64
    let z: Int64
}
