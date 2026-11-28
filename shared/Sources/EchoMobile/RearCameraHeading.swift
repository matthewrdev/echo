import Foundation

public enum RearCameraHeading {
    /// Core Motion rotates reference coordinates into device coordinates.
    /// Transform the rear camera's -Z axis back into the north/west/up frame.
    public static func degrees(m31: Double, m32: Double) -> Double? {
        guard m31.isFinite, m32.isFinite, hypot(m31, m32) >= 0.1 else { return nil }
        let value = atan2(m32, -m31) * 180 / .pi
        return (value + 360).truncatingRemainder(dividingBy: 360)
    }
}
