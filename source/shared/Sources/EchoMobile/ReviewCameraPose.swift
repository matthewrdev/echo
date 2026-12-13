import Foundation
import simd

public struct ReviewCameraPose {
    public let centre: SIMD3<Double>
    public let right: SIMD3<Double>
    public let down: SIMD3<Double>
    public let forward: SIMD3<Double>
    public let halfWidth: Double
    public let halfHeight: Double

    public init(camera: DesktopCamera, statistics: QualityPhotoStatistics?) {
        centre = SIMD3(camera.centre)
        let r = camera.rotation
        right = SIMD3(r[0], r[3], r[6])
        down = SIMD3(r[1], r[4], r[7])
        forward = SIMD3(r[2], r[5], r[8])
        let focal = camera.focalPixels ?? statistics?.refinedFocalPixels ?? 0
        if let statistics, statistics.width > 0, statistics.height > 0, focal > 0 {
            halfWidth = Double(statistics.width) / (2 * focal)
            halfHeight = Double(statistics.height) / (2 * focal)
        } else {
            halfWidth = tan(.pi / 6)
            halfHeight = halfWidth * 0.75
        }
    }

    public func corners(distance: Double) -> [SIMD3<Double>] {
        let offsets: [SIMD2<Double>] = [SIMD2(-1.0, -1.0), SIMD2(1, -1), SIMD2(1, 1), SIMD2(-1, 1)]
        return offsets.map { offset in
            let horizontal = right * offset.x * halfWidth
            let vertical = down * offset.y * halfHeight
            return centre + distance * (forward + horizontal + vertical)
        }
    }
}
