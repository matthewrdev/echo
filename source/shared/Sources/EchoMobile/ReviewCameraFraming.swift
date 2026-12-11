import Foundation

public enum ReviewCameraFraming {
    public static func distance(radius: Double, aspectRatio: Double, verticalFieldOfView: Double) -> Double {
        let halfVertical = min(179, max(1, verticalFieldOfView)) * .pi / 360
        let halfHorizontal = atan(tan(halfVertical) * max(0.01, aspectRatio))
        return max(0.001, radius) * 1.1 / sin(min(halfVertical, halfHorizontal))
    }
}
