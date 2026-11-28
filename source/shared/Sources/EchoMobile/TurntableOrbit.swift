import simd

public enum TurntableOrbit {
    /// Drag deltas use screen points with positive Y upwards on both platforms.
    public static func rotate(
        transform: simd_float4x4, pivot: SIMD3<Float>, delta: SIMD2<Float>
    ) -> simd_float4x4 {
        let orientation = simd_quatf(transform)
        let yaw = simd_quatf(angle: -delta.x * 0.005, axis: SIMD3(0, 1, 0))
        let front = orientation.act(SIMD3<Float>(0, 0, -1))
        let right = orientation.act(SIMD3<Float>(1, 0, 0))
        let elevation = asin(max(-1, min(1, front.y)))
        let pitchAngle = max(-1.55 - elevation, min(1.55 - elevation, delta.y * 0.005))
        let pitch = simd_quatf(angle: pitchAngle, axis: yaw.act(right))
        let rotation = pitch * yaw
        let position = SIMD3(transform.columns.3.x, transform.columns.3.y, transform.columns.3.z)
        var result = simd_float4x4(simd_normalize(rotation * orientation))
        result.columns.3 = SIMD4(pivot + rotation.act(position - pivot), 1)
        return result
    }
}
