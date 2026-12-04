import Foundation

struct MeshBoundaryReport: Encodable {
    let triangleCount: Int
    let weldedVertexCount: Int
    let boundaryEdgeCount: Int
    let nonManifoldEdgeCount: Int
    let degenerateTriangleCount: Int
    let componentCount: Int
    let components: [MeshBoundaryComponent]
    let note =
        "Exact-position welding removes UV seams. Boundary components include the exterior scan perimeter; closed loops are candidates, not confirmed holes. Counts describe currently visible geometry/LOD."
}
