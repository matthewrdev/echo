import EchoMobile
import Foundation

struct ProjectArtifactFilter: Codable, Identifiable {
    var id = UUID().uuidString
    var kind = "geographic"
    var enabled = true
    var polygonIds: [String] = []
    var polygonMode = "frustumIntersection"
    var imageSets: [String] = []
    var boundary: BoundarySnapshot?
    var bufferMetres: Double?
    var demSourceId: String?
    var rangeMetres = 2000.0
    var clearanceMetres = 5.0
    var cameraHeightOffsetMetres: Double?

    var title: String {
        switch kind {
        case "excludeArea": return "Exclude from area"
        case "dem": return "DEM visibility"
        case "imageSet": return "Image sets"
        default: return polygonMode == "cameraLocation" ? "Camera location" : "Frustum intersection"
        }
    }

    var symbol: String {
        switch kind {
        case "excludeArea": return "minus.circle"
        case "dem": return "mountain.2"
        case "imageSet": return "photo.stack"
        default: return "map"
        }
    }
}
