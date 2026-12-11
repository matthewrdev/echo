import SceneKit

struct CropHandleDrag {
    let name: String
    let origin: SIMD3<Float>
    let axis: SIMD3<Float>
    let screenAxis: SIMD2<Float>
    let span: Float

    func position(translation: CGPoint) -> SCNVector3 {
        let movement = SIMD2(Float(translation.x), Float(translation.y))
        let fraction = simd_dot(movement, screenAxis) / simd_length_squared(screenAxis)
        return SCNVector3(origin + axis * fraction * span)
    }
}
