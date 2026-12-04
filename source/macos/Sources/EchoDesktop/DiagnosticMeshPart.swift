import SceneKit

struct DiagnosticMeshPart {
    let vertices: SCNGeometrySource
    let elements: [SCNGeometryElement]
    let transform: simd_float4x4
}
