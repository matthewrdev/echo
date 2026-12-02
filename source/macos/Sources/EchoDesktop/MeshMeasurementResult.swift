import Foundation

struct MeshMeasurementResult: Decodable {
    let runId: String?
    let lengthUnit: String
    let surfaceKind: String?
    let sourceArtifact: String?
    let faces: Int
    let components: Int
    let boundaryEdges: Int
    let nonManifoldEdges: Int
    let windingConflicts: Int
    let degenerateFaces: Int
    let surfaceArea: Double
    let enclosedVolume: Double?
    let closed: Bool
    let volumeDefinition: String

    var areaUnit: String { lengthUnit == "metres" ? "m²" : "model units²" }
    var volumeUnit: String { lengthUnit == "metres" ? "m³" : "model units³" }
    var surfaceTitle: String { surfaceKind == "inferredHull" ? "Inferred hull" : "Model" }
}
