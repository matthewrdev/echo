import Foundation

struct ProjectArtifact: Codable, Identifiable {
    var id = UUID().uuidString
    var name = "Untitled artefact"
    var imageIds: [String]?
    var geoPolygonIds: [String]?
    var geoPolygonId: String?
    var filterInputImageIds: [String]? = nil
    var filters: [ProjectArtifactFilter]? = nil
    var settings: ProcessingSettings?
    var metadata: [String: String] = [:]

    mutating func excludeImages(_ ids: Set<String>, projectIDs: [String]) {
        imageIds = (imageIds ?? projectIDs).filter { !ids.contains($0) }
        filterInputImageIds = nil
    }
}
