package enum MeshViewMode: String, CaseIterable {
    case textured = "Textured"
    case solid = "Solid"
    case wireframe = "Wireframe"
    case holes = "Holes"
    case density = "Texel density"
    case inclination = "Inclination"
    case normals = "Normals"

    package var usesAtlas: Bool { self == .textured || self == .density }

    package func detectHoles(in surface: Surface?) throws -> [SurfaceHole]? {
        guard self == .holes, let surface else { return nil }
        let holes = try SurfaceHoleDetector.find(in: surface)
        try Task.checkCancellation()
        return holes
    }
}
