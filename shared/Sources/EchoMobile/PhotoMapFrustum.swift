import CoreLocation
import Foundation

public struct PhotoMapFrustum {
    public init() {}
    public func corners(location: PhotoLocation, distance: Double) -> [CLLocationCoordinate2D] {
        guard let heading = location.heading, let pitch = location.pitch, abs(location.latitude) <= 85 else {
            return []
        }
        let yaw = heading * .pi / 180
        let tilt = pitch * .pi / 180
        let roll = (location.roll ?? 0) * .pi / 180
        let forward = [sin(yaw) * cos(tilt), sin(tilt), -cos(yaw) * cos(tilt)]
        let right = [cos(yaw), 0, sin(yaw)]
        let down = [forward[1] * right[2], forward[2] * right[0] - forward[0] * right[2], -forward[1] * right[0]]
        let rolledRight = (0..<3).map { right[$0] * cos(roll) + down[$0] * sin(roll) }
        let rolledDown = (0..<3).map { down[$0] * cos(roll) - right[$0] * sin(roll) }
        let halfWidth = tan((location.horizontalFieldOfView ?? 60) * .pi / 360) * distance
        let halfHeight = tan((location.verticalFieldOfView ?? 45) * .pi / 360) * distance
        return [
            [-halfWidth, -halfHeight], [halfWidth, -halfHeight], [halfWidth, halfHeight], [-halfWidth, halfHeight],
        ].map { pixel in
            let east = rolledRight[0] * pixel[0] + rolledDown[0] * pixel[1] + forward[0] * distance
            let south = rolledRight[2] * pixel[0] + rolledDown[2] * pixel[1] + forward[2] * distance
            let metresPerDegree = Double.pi / 180 * 6_378_137
            return CLLocationCoordinate2D(
                latitude: location.latitude - south / metresPerDegree,
                longitude: (location.longitude + east / (metresPerDegree * cos(location.latitude * .pi / 180)) + 540)
                    .truncatingRemainder(dividingBy: 360) - 180)
        }
    }
}
