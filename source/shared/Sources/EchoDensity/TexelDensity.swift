import Foundation
import simd

public struct TexelDensity: Sendable {
    public let perFace: [Double]
    public let range: ClosedRange<Double>
    public let average: Double

    public init?(
        faceCount: Int, width: Int, height: Int, face: (Int) -> SIMD3<Int>,
        point: (Int) -> SIMD3<Double>, uv: (Int) -> SIMD2<Double>
    ) {
        guard faceCount > 0, width > 0, height > 0 else { return nil }
        let pixels = Double(width) * Double(height)
        var values = [Double]()
        values.reserveCapacity(faceCount)
        var minimum = Double.infinity
        var maximum = 0.0
        var totalArea = 0.0
        var totalTexels = 0.0

        // Both areas are doubled. Keep the original face order for SceneKit hit tests.
        for index in 0..<faceCount {
            let face = face(index)
            let origin = point(face[0])
            let area = simd_length(simd_cross(point(face[1]) - origin, point(face[2]) - origin))
            let a = uv(face[0])
            let b = uv(face[1])
            let c = uv(face[2])
            let texels = abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) * pixels
            guard area > 0, area.isFinite, (texels / area).isFinite else {
                values.append(.nan)
                continue
            }
            let value = sqrt(texels / area)
            minimum = min(minimum, value)
            maximum = max(maximum, value)
            values.append(value)
            totalArea += area
            totalTexels += texels
        }
        guard totalArea > 0, totalArea.isFinite, totalTexels.isFinite else { return nil }
        range = minimum...maximum
        perFace = values
        average = sqrt(totalTexels / totalArea)
    }
}
