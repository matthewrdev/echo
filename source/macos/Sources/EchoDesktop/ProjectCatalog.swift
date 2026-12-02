import Foundation

struct ProjectCatalog: Codable {
    var artifacts = [ProjectArtifact(id: "default", name: "Default")]
    var geoPolygons: [ProjectGeoPolygon] = []
    var terrainLayers: [ProjectTerrainLayer] = []
    var activeArtifactId: String?
}
