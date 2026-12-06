import Foundation

struct ProjectDemSource: Codable, Identifiable {
    var id = UUID().uuidString
    var name = "Untitled DEM"
    var source = ""
    var verticalDatum = "unknown"
    var providerId: String?
    var attribution = ""
}
