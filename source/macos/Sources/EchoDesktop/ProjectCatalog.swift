import Foundation

struct ProjectCatalog: Codable {
    var artifacts = [ProjectArtifact(id: "default", name: "Default")]
    var geoPolygons: [ProjectGeoPolygon] = []
    var terrainLayers: [ProjectTerrainLayer] = []
    var demSources: [ProjectDemSource]? = nil
    var activeArtifactId: String?

    mutating func registerCrop(_ crop: GpsPolygon) -> String {
        var id = crop.id
        while let existing = geoPolygons.first(where: { $0.id == id }) {
            if existing.vertices == crop.vertices { return id }
            id += "-crop"
        }
        geoPolygons.append(
            ProjectGeoPolygon(id: id, name: "Map area \(geoPolygons.count + 1)", vertices: crop.vertices))
        return id
    }
}
