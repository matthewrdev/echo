import Foundation

enum TerrainSourceKind: String, Codable, CaseIterable, Identifiable {
    case elevation, imagery
    var id: String { rawValue }
    var title: String { self == .elevation ? "Elevation (DEM)" : "Imagery" }
}
