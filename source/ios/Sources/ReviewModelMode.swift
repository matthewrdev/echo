import Foundation

enum ReviewModelMode: String, CaseIterable, Identifiable {
    case textured = "Textured"
    case density = "Texel density"
    case solid = "Solid"
    case wireframe = "Wireframe"

    var id: String { rawValue }
}
