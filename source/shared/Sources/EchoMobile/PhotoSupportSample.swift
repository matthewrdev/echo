import Foundation
import simd

public struct PhotoSupportSample: Identifiable, Sendable {
    public let id: Int
    public let position: SIMD3<Double>
    public let photoIDs: [String]
    public let angleDegrees: Double
    public let suggestedPosition: SIMD3<Double>?

    public static func samples(in review: DesktopReview) -> [PhotoSupportSample] {
        guard let support = review.pointPhotos, support.count == review.points.count else { return [] }
        let cameras = Dictionary(review.cameras.map { ($0.id, $0.centre) }, uniquingKeysWith: { first, _ in first })
        return review.points.enumerated().compactMap { index, coordinates in
            guard coordinates.count == 3, coordinates.allSatisfy(\.isFinite) else { return nil }
            let point = SIMD3<Double>(coordinates)
            let ids = Array(Set(support[index])).sorted().filter { cameras[$0]?.count == 3 }
            guard !ids.isEmpty else { return nil }
            let offsets = ids.compactMap { id -> SIMD3<Double>? in
                let offset = SIMD3<Double>(cameras[id]!) - point
                return simd_length(offset) > 1e-8 ? offset : nil
            }
            var angle = 0.0
            for first in offsets.indices {
                for second in offsets.indices where second > first {
                    let cosine = simd_dot(simd_normalize(offsets[first]), simd_normalize(offsets[second]))
                    angle = max(angle, acos(min(1, max(-1, cosine))))
                }
            }
            let suggestion = offsets.first.map { offset in
                let direction = simd_normalize(offset)
                let reference = abs(direction.y) < 0.9 ? SIMD3<Double>(0, 1, 0) : SIMD3<Double>(1, 0, 0)
                let sideways = simd_normalize(simd_cross(direction, reference))
                return point + simd_length(offset) * (direction * cos(.pi / 6) + sideways * sin(.pi / 6))
            }
            return PhotoSupportSample(
                id: index, position: point, photoIDs: ids, angleDegrees: angle * 180 / .pi,
                suggestedPosition: suggestion)
        }
    }
}
