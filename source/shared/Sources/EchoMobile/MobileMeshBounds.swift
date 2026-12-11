import Foundation
import simd

public struct MobileMeshBounds: Sendable {
    public let minimum: SIMD3<Double>
    public let maximum: SIMD3<Double>

    public init(minimum: SIMD3<Double>, maximum: SIMD3<Double>) {
        self.minimum = minimum
        self.maximum = maximum
    }

    public var size: SIMD3<Double> { maximum - minimum }
    public func contains(_ point: SIMD3<Double>) -> Bool {
        point.x >= minimum.x && point.y >= minimum.y && point.z >= minimum.z
            && point.x <= maximum.x && point.y <= maximum.y && point.z <= maximum.z
    }
}
