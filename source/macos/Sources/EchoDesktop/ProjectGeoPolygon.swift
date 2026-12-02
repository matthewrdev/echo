import Foundation

struct ProjectGeoPolygon: Codable, Identifiable {
    var id = UUID().uuidString
    var name = "Untitled polygon"
    var vertices: [GpsPolygonVertex] = []
}
