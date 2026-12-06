import Foundation

struct ProjectCatalog: Codable {
    var artifacts = [ProjectArtifact(id: "default", name: "Default")]
    var geoPolygons: [ProjectGeoPolygon] = []
    var terrainLayers: [ProjectTerrainLayer] = []
    var demSources: [ProjectDemSource]? = nil
    var activeArtifactId: String?
}
