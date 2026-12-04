import Foundation

struct ExportedModelMetadata: Decodable {
    let schemaVersion: Int
    let axisConvention: String
    let referenced: Bool
    let cameras: [CameraPose]

    var validCameras: [CameraPose] {
        cameras.filter { $0.centre.count == 3 && $0.centre.allSatisfy(\.isFinite) }
    }
}
