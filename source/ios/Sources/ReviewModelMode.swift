import Foundation

enum ReviewModelMode: String, CaseIterable, Identifiable {
    case textured = "Textured"
    case solid = "Solid"
    case wireframe = "Wireframe"

    var id: String { rawValue }
}
