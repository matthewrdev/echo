package enum MeshViewMode: String, CaseIterable {
    case textured = "Textured"
    case solid = "Solid"
    case wireframe = "Wireframe"
    case density = "Texel density"
    case inclination = "Inclination"
    case normals = "Normals"

    package var usesAtlas: Bool { self == .textured || self == .density }
}
