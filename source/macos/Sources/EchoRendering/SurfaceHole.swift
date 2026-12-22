import simd

package struct SurfaceHole {
    package let centre: SIMD3<Double>
    package let normal: SIMD3<Double>
    package let radius: Double
    package let projectedArea: Double
    // Each directed edge starts at corner (index % 3) of the original face (index / 3).
    package let edges: [Int]
}
