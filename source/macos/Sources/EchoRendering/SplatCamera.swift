import simd

package struct SplatCamera {
    package var orientation: simd_quatf
    package var zoom: Float = 1
    package var pan = SIMD2<Float>.zero

    package init(view: ModelRenderView = .front) {
        let offset = view.offset
        let up = view.up
        let back = simd_normalize(SIMD3<Float>(Float(offset.x), Float(offset.y), Float(offset.z)))
        let right = simd_normalize(simd_cross(SIMD3<Float>(Float(up.x), Float(up.y), Float(up.z)), back))
        orientation = simd_quatf(simd_float3x3(columns: (right, simd_cross(back, right), back)))
    }

    package mutating func rotate(x: Float, y: Float) {
        let yaw = simd_quatf(angle: x, axis: SIMD3(0, 1, 0))
        let pitch = simd_quatf(angle: y, axis: SIMD3(1, 0, 0))
        orientation = simd_normalize(yaw * orientation * pitch)
    }
}
