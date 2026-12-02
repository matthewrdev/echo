import Foundation

struct ProjectTerrainLayer: Codable, Identifiable {
    var id = UUID().uuidString
    var name = "Untitled terrain"
    var elevationSource = ""
    var imagerySource: String?
    var metadata: [String: String] = [:]
}
