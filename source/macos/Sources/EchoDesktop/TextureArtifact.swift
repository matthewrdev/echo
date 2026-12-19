import EchoAtlas
import Foundation

struct TextureArtifact: Decodable, AtlasArtifact {
    private enum CodingKeys: String, CodingKey {
        case uvsFile, size, meshFile, chartCount, coverageFraction, gutterPixels, texelsPerWorldUnit
        case reusedIslandCount, sharedSwatchCount
    }

    var uvsFile = "uvs.json"
    var uvs: [[Double]] = []
    let size: Int
    var meshFile = "mesh.json"
    let chartCount: Int?
    let coverageFraction: Double?
    var gutterPixels: Int? = nil
    var texelsPerWorldUnit: Double? = nil
    var reusedIslandCount: Int? = nil
    var sharedSwatchCount: Int? = nil
}
