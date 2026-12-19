import simd

struct SurveyTriangle {
    let a: SIMD3<Double>
    let b: SIMD3<Double>
    let c: SIMD3<Double>
    var centre: SIMD3<Double> { (a + b + c) / 3 }
    var normal: SIMD3<Double> { simd_cross(b - a, c - a) }

    func distanceSquared(to point: SIMD3<Double>) -> Double {
        let n = normal
        let length = simd_length_squared(n)
        if length > 0, simd_dot(simd_cross(b - a, point - a), n) >= 0,
            simd_dot(simd_cross(c - b, point - b), n) >= 0, simd_dot(simd_cross(a - c, point - c), n) >= 0
        {
            let h = simd_dot(point - a, n)
            return h * h / length
        }
        func segment(_ p: SIMD3<Double>, _ q: SIMD3<Double>) -> Double {
            let delta = q - p
            let length = simd_length_squared(delta)
            guard length > 0 else { return simd_length_squared(point - p) }
            let fraction = max(0, min(1, simd_dot(point - p, delta) / length))
            return simd_length_squared(point - p - delta * fraction)
        }
        return min(segment(a, b), segment(b, c), segment(c, a))
    }

    func blocks(from point: SIMD3<Double>, toward sun: SIMD3<Double>) -> Bool {
        let edge = b - a
        let cross = simd_cross(sun, c - a)
        let determinant = simd_dot(edge, cross)
        guard abs(determinant) > 1e-15 else { return false }
        let u = simd_dot(point - a, cross) / determinant
        guard u >= 0, u <= 1 else { return false }
        let q = simd_cross(point - a, edge)
        let v = simd_dot(sun, q) / determinant
        return v >= 0 && u + v <= 1 && simd_dot(c - a, q) / determinant > 1e-8
    }
}
